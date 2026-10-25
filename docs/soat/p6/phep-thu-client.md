# P6.0a — Phép thử client S1–S10: hỏi client THẬT trước khi viết mã bàn bài

Ngày 2026-10-10. Nhánh `p6/probes` (cắt từ `main` = `696d5c1`). Client: bản build `C:\SourceCode\Client\build\web-mobile`,
commit `9d4f89c7` (bản đang chạy production) — chỉ đọc, không sửa tệp nào. Server: **không có** — một server giả viết theo
`docs/THIET-KE-P6.md` §5.8–§5.14 (`e2e/stub/client-front.mjs`, `e2e/stub/tienlen-world.mjs`), chạy trên máy viết code.

Tệp này được viết làm hai lượt, và lịch sử git giữ thứ tự đó:

1. **Điều mong đợi** của từng phép thử (mục 2) — viết và commit **trước** lần chạy đầu tiên của phép thử đó. Mỗi điều mong đợi là
   của bản thiết kế, kèm dòng client mà nó dựa vào. Chỗ nào người viết phép thử tự đọc mã và đoán thêm điều bản thiết kế không
   nói thì ghi nhãn **[ĐỌC THÊM]** — để lúc có kết quả biết điều nào là của thiết kế, điều nào là của người thử.
2. **Kết quả** (mục 3 trở đi) — điền sau khi chạy: đã thấy gì (con số), phép đối chứng, phán quyết, câu nào của bản thiết kế
   phải đổi.

Viết tắt client như bản thiết kế (gốc `Client/assets/`): TLFS, TVC, TLV, TIV, GPM, GNH, GNRH, LVC, BFS, NV, TFS, BGPV, GBPV, COP.

---

## 1. Cách thử

- **Server giả.** `client-front.mjs` đứng thay Caddy + api: phát bản build thật (bố cục release của `tools/client_release.py`,
  CSP và luật cache của production), ba lệnh khởi động, `/id` (đăng ký, đăng nhập, `loginToken`), và WebSocket ở **cả hai bộ mã** (khung văn
  bản JSON trên đường `-json`, khung nhị phân MessagePack trên đường còn lại). `tienlen-world.mjs` đứng thay máy chủ bàn: lệnh
  sảnh (`300`, `313`, `310`, `303`, `307`/`308`), `cmd 100` có / không `lr`, khung phòng `[3]` `[4]` `[5]`, khung bàn `202`,
  `200`, `203`, `5`, `250`–`254`, `1`. Mỗi ô của mỗi khung ghi dòng client đọc nó. Nó **không** thiết kế server: không tiền,
  không luật; ghế khác do chính phép thử đóng; phép thử ra lệnh từng khung, giữ khung, đóng socket bằng mã tuỳ chọn, đổi cách
  một đường slot trả lời.
- **Client thật** chạy trong Chromium ghim của Playwright 1.63 (bản 1243), 1280 × 720. Người chơi đi đúng đường của người chơi:
  sảnh → danh sách bàn Tiến Lên → **chạm thật** (chuột, qua đường input của engine) vào ô mức cược → `313` → client tự đổi sang
  socket của slot → JoinRoom → `202` → cảnh bàn. Hai chỗ không chạm thật, ghi rõ: biểu tượng game ở sảnh (gọi
  `LobbyViewController.playGame(1)` — đúng hàm biểu tượng gọi) và form đăng ký (`RegisterPopup.registerAcc`, như
  `e2e/login-flow.mjs`).
- **Mắt và tai** (`e2e/probes/page-probe.mjs`, cài trước mọi script của client, không sửa gì của client): (a) ghi mọi WebSocket
  trang mở — đường, lúc xin, lúc mở, lúc đóng, **mã đóng trang đọc được**; (b) bọc **từ bên ngoài** các hàm của chính client
  (tìm theo tên lớp đã đăng ký) để biết *khi nào* một khung tới tay cảnh nào, khi nào thanh đồng hồ bắt đầu; (c) một bộ lấy mẫu
  ~60 lần/giây ghi mọi **thay đổi** của thứ người chơi thấy: cảnh, toast và độ mờ của nó, màn đen chuyển cảnh, màn che chờ, nút
  và ghế của bàn. Đồng hồ của trang và của server giả là một (cùng máy).
- **"Chữ đọc được bao lâu"** = tổng thời gian toast mang đúng câu đó đang bật, độ mờ ≥ 80 %, và màn đen chuyển cảnh < 20 %.
- **Đối chứng.** Mỗi phép thử chạy thêm một lượt với server giả **cố ý sai đúng một điều** mà phép thử hỏi; kết quả phải khác.
  Phép thử không phân biệt được đúng với sai thì không phải phép thử.
- **Giữ lại để chạy lại.** `node e2e/probes/run.mjs [S1 …]` in một dòng phán quyết cho mỗi phép thử và thoát khác 0 khi client
  không còn làm điều đã ghi nhận — một bản client mới không được lặng lẽ đổi các hành vi này.

S6 (Caddy: đường theo slot, `lb_policy first`) là phép thử của **staging**, không phải của client: không nằm trong tệp này.

---

## 2. Điều mong đợi — viết TRƯỚC khi chạy

### S1 — chuỗi `203 → 202 → cmd 5` đưa mọi nút về đúng trạng thái (§5.10)

Bàn 4 ghế: chủ bàn H (máy đóng), khách G (máy đóng), và tôi (client thật, không phải chủ bàn).

| Ca | Server gửi | Mong đợi ở client | Dựa vào |
|---|---|---|---|
| a — ghế vẫn gắn nguyên, tôi ĐÃ sẵn sàng, G thành chủ bàn | `200 t=2 {H}`, `203 {G}`, `202` (C của G), `cmd 5 {tôi}` | nút SẴN SÀNG ẩn; biểu tượng sẵn sàng của tôi BẬT; G có biểu tượng chủ bàn, không có biểu tượng sẵn sàng; không có nút BẮT ĐẦU; trạng thái WAITING | `203` ẩn SẴN SÀNG vô điều kiện và xoá biểu tượng sẵn sàng của chủ bàn mới (TLFS:614-626); `202` xoá mọi biểu tượng, dựng lại ghế, hiện lại SẴN SÀNG (TLFS:658-714, 1365-1373, 1470-1477, 1488-1495); `cmd 5` của tôi bật biểu tượng, ẩn nút (TLFS:628-633) |
| b — ghế vẫn gắn nguyên, tôi ĐÃ sẵn sàng, TÔI thành chủ bàn, G đang sẵn sàng | `200 t=2 {H}`, `203 {tôi}`, `202` (C của tôi), `cmd 5 {G}` | SẴN SÀNG ẩn; biểu tượng sẵn sàng của tôi TẮT; tôi có biểu tượng chủ bàn; **BẮT ĐẦU hiện**; chạm BẮT ĐẦU ⇒ client gửi `[5,"Simms",rid,{cmd:5}]` | nút BẮT ĐẦU chỉ được xét khi `cmd 5` của người khác tới (TLFS:628-633, 1460-1468); BẮT ĐẦU là cùng lệnh `5` (TLFS:244-255) |
| c — ghế vừa gắn lại (rớt socket lúc chờ), tôi không phải chủ bàn, G đang sẵn sàng | sau nối lại: `[1,true]`, `100 lr`, JoinRoom ⇒ `[3,true,0,rid,""]`, `202 gS:1`, `cmd 5 {G}` — **không** có `cmd 5` của tôi (cờ mất cùng lần gắn cũ) | bàn được dựng lại; **SẴN SÀNG hiện**; biểu tượng của tôi tắt, của G bật; chạm SẴN SÀNG ⇒ client gửi `cmd 5`; nhận lại `cmd 5 {tôi}` ⇒ biểu tượng bật, nút ẩn | `[1,true]` xoá trắng bàn (GPM:559-562 → TLFS:491-510); `100` có `lr` ⇒ JoinRoom (TLFS:590-609); `202` + `prepareNewGame` |
| d — ghế vừa gắn lại, TÔI là chủ bàn, G đang sẵn sàng | như c, `202` có C của tôi, rồi `cmd 5 {G}` | **BẮT ĐẦU hiện** | như b |
| e — ghế vẫn gắn nguyên, tôi CHƯA sẵn sàng, G thành chủ bàn | `200 t=2 {H}`, `203 {G}`, `202` | **SẴN SÀNG hiện** (và chạm được) | `203` ẩn nút, `202` hiện lại |

| f — *thêm sau lượt chạy đầu của S1, viết trước khi chạy ca này*: ghế vẫn gắn nguyên, TÔI đang là chủ bàn (BẮT ĐẦU đang hiện vì G và K sẵn sàng), quyền chủ bàn bị chuyển sang G (ca "chủ bàn không bấm bắt đầu trong 15 s", §5.10) | `203 {G}`, `202` (C của G), `cmd 5 {K}` | thiết kế: "chủ bàn cũ thành ghế thường, chưa sẵn sàng" ⇒ **BẮT ĐẦU ẩn, SẴN SÀNG hiện**. **[ĐỌC THÊM, sau khi thấy kết quả đối chứng 2]** `btn_begin` chỉ bị đụng bởi `checkBeginButtonState` (chạy khi `203` gọi tên *mình*, `cmd 5` của người khác khi mình là chủ bàn, ghế bị gỡ), cú bấm của chính nó, `initUI` và `startGame`; `203` gọi tên người khác và `202` **không** tắt nó ⇒ đoán: BẮT ĐẦU **vẫn hiện** ở chủ bàn cũ, cùng lúc với SẴN SÀNG | TLFS:614-626, 1460-1468, 1470-1477 |

- Bật "Tự Động Sẵn Sàng": sau mỗi `202` lúc chờ, client không phải chủ bàn **tự gửi** `cmd 5` (TLFS:1476) — server nhận thêm
  một `cmd 5` trùng; trạng thái cuối như trên.
- **Đối chứng 1 (ví dụ của chính bản thiết kế): bỏ `202` sau `203`** ở ca e ⇒ nút SẴN SÀNG của tôi ẩn và không bao giờ hiện lại
  (TLFS:622) — thế khoá chết F14.
- **Đối chứng 2: bỏ các `cmd 5` phát lại** sau `202` ở ca b ⇒ BẮT ĐẦU không hiện dù G đã sẵn sàng ở server.

### S2 — ba số đo (§5.3, §5.10, §5.11)

| Số đo | Mong đợi | Dựa vào |
|---|---|---|
| Khe đổi cảnh danh sách bàn → bàn: từ lúc `202` tới tay TVC đến lúc khung tới tay TLFS. Trong khe đó `250 / 251 / 252 / 102` bị **bỏ** | một lần mờ 0,25 s + dựng cảnh đã nạp sẵn; **dưới 1 s** (§5.11 "dự kiến dưới 1 s"). Đo ở ba đường: vào bàn mới từ danh sách bàn; tải lại trang giữa ván (sảnh → `lr` → danh sách bàn → bàn); nối lại tại chỗ (đang ở cảnh bàn: khe = 0) | TVC:386-399 (chỉ xếp hàng `202 / 200 / 5 / 203`), TVC:318-384 (`fadeIn(…, .25)` rồi `runSceneImmediate`), TLFS:650-651, 802 (TLFS tự xếp hàng khi `root` chưa bật) |
| Hoạt ảnh chia: từ lúc `250` tới tay TLFS đến lúc thanh lượt đầu chạy (`startCountDown`) | **2,0–2,5 s** (thiết kế cộng 2.500 ms cho lượt đầu, §5.3) | lá thứ i bắt đầu sau 0,2 + 0,08·i s, bay `khoảng cách / 700` s; lượt đầu khởi động khi lá thứ 13 bay xong (TLFS:1199-1207, 1236-1238) |
| Nhịp ping khi tab **hiện** | một ping 5 s sau `[1,true]` và 5 s sau mỗi pong ⇒ chu kỳ ≈ 5 s | GNRH:70-88; GPM:546, 732-735 |
| Nhịp ping khi tab **ẩn** | bản thiết kế không nêu con số (chỉ nói "đo ở S2"). **[ĐỌC THÊM]** engine tạm dừng khi tab ẩn ⇒ vòng ping (một tween) đứng ⇒ **không có ping nào** trong lúc ẩn; khi tab hiện lại: một ping ngay (GNRH:59-68) và TLFS tự rời bàn (đang chờ) hoặc tự nối lại (đang chơi) (TLFS:520-522) | GNRH:70-88 (vòng ping là `tween(this.node)`); `Game._onHide` → `pause()` |

### S3 — ngồi xem bằng `202 gS:3` (§5.10)

Bàn 4 ghế, chủ bàn H và khách G (máy đóng) chơi; tôi ngồi đó mà **chưa sẵn sàng**.

| Ca | Server gửi | Mong đợi ở client | Dựa vào |
|---|---|---|---|
| a — lúc chia | cho tôi: `202 gS:3` **không** `re` (không `250`) | trạng thái VIEWING; danh tính ghế khác hiện (bàn 4 ghế, `gS > 1`); **không lá nào** được vẽ | TLFS:668-669, 699-700; TS §6.3 |
| b — trong ván | `251` đánh / bỏ lượt của H, G | thanh đồng hồ chạy ở ghế tới lượt; chữ "Bỏ" ở ghế bỏ lượt; không lá nào trên bàn (bài bật ra từ chồng rỗng) | TLFS:746-770, 1013-1019, 1144-1149, 1255-1272 |
| c — kết ván thường | `252` có `fP` | số tiền thắng / thua hiện ở từng ghế; sau `tfeg` client tự về WAITING và hiện SẴN SÀNG | TLFS:771-789 (VIEWING ⇒ `finishThisGame`), 885-1004 |
| d — cuối pha kết quả của ván thường | `202 gS:1` + phát lại `cmd 5` | bàn chờ; SẴN SÀNG hiện; chạm ⇒ `cmd 5` | §5.10 "mỗi ghế vừa ngồi xem nhận một `202` chờ mới" |
| e — ăn trắng | `252` **không** `fP`, không có dòng của tôi | **[ĐỌC THÊM]** client về WAITING ngay; không chạy hoạt ảnh chia (tay bài rỗng) nên `finishPhatBai` không bao giờ chạy ⇒ **không số tiền nào hiện**, không đồng hồ kết ván; client không tự làm gì thêm | TLFS:782-789, 1178-1238 |
| f — cuối pha kết quả của ván ăn trắng | `202 gS:1` + phát lại `cmd 5` | bàn chờ; SẴN SÀNG hiện (thiết kế: "sau ăn trắng, client đang xem không tự hiện lại nút SẴN SÀNG") | §5.10 |

- **[ĐỌC THÊM]** `prepareNewGame` chỉ *bật* nút SẴN SÀNG khi WAITING, không bao giờ *tắt* nó (TLFS:1476). Tôi ngồi từ trước lúc
  chia, chưa bấm ⇒ nút đang hiện ⇒ sau `202 gS:3` nút **vẫn hiện suốt ván** và bấm được (client gửi `cmd 5` giữa ván). Ca "nút
  không tự hiện lại" chỉ xảy ra với người **vào bàn giữa ván** (nhận `202 gS:3` ngay lúc ngồi). Thử cả hai.
- **Đối chứng: không gửi `202 gS:3` lúc chia** ⇒ client ở WAITING suốt ván; `252` thường làm nó đi nhánh ăn trắng (F16): gọi
  `startGame([], …)` — không số tiền nào hiện ở ghế nào.

### S4 — gỡ ghế ở cuối pha kết quả bằng `[4,true,0,0,0,<câu>]` (§5.10, §5.12)

Bàn 2 ghế, tôi và H chơi một ván; H thắng. `tfeg` = 5.000 ms. Server gửi `252`, chờ hết pha kết quả (thường: `tfeg` + 1.500 ms;
ăn trắng: `tfeg` + 2.000 + 2.500 + 1.500 ms — §5.3), rồi gửi cho tôi `[4,true,0,0,0,"Số dư không đủ cho ván tiếp theo ở mức
cược này."]`.

- Mong đợi: client **rời ngay** về danh sách bàn (`scene_tableView`); câu đó hiện thành toast ở danh sách bàn, **đọc được ≥ 2 s**
  (0,2 s hiện + 2 s giữ + 0,3 s tắt), bắt đầu khoảng 0,5 s sau khi cảnh danh sách bàn nạp xong. Như nhau cho ván thường và ván
  ăn trắng. Dựa vào: TLFS:536-544 (`ok` true, `reason` ≠ 3 ⇒ `super.handleLeaveRoomResponse` ⇒ `leaveRoom()`; chuỗi ở chỉ số 5
  ≠ "" ⇒ `pendingErrorMgs`), BFS:162-164, TLFS:524-525, 283-307 (`backToTableList`), TVC:98-104 (hiện sau 0,5 s), NV:51-92.
- Sau đó client tự đóng socket của slot và mở lại socket sảnh (GPM:138-152), hỏi `300`.
- **Đối chứng: cùng khung với `reason 3`** (`[4,true,0,0,3,<câu>]`, cách bản nháp từng định dùng) gửi lúc bàn đang chờ ⇒ client
  **không rời** (chỉ đặt cờ, TLFS:541) — không cảnh nào đổi, không toast nào.

### S5 — `cmd 100` mang `lr` trỏ slot KHÁC tới giữa bàn (§4.4, việc sau)

Tôi ngồi ở bàn trên slot 1. Server gửi trên socket slot 1 một `[5,{cmd:100, …, lr:{rid, sid:2, gid:1}}]` không ai xin.

- Mong đợi: client gọi `JoinRoom(lr.rid, 2, "")` (TLFS:595-601) ⇒ `sid` khác `serverId` ⇒ tra `servers[]`, **đóng socket slot
  1, mở endpoint slot 2 cùng token, đăng nhập** (GPM:104-128); `[1,true]` ⇒ gửi `[3,"Simms",rid,""]` rồi xoá trắng bàn
  (GPM:559-562); `cmd 100` của slot 2 (có `lr`) ⇒ một JoinRoom **thứ hai** trên cùng socket; mỗi JoinRoom được trả
  `[3,true,0,rid,""]` + `202` ⇒ bàn hiện lại trên slot 2, màn che tắt. Thử ở hai trạng thái: đang chờ, và đang chơi (`202
  re:1`).
- **Đối chứng: `lr.sid` không có trong `servers[]`** (số 7) ⇒ không có gì xảy ra: một dòng `console.error` ("no server
  found"), socket slot 1 còn nguyên, bàn còn nguyên (GPM:129-134).

### S7 — host bị giết giữa ván (§5.8, §5.16, §7)

Tôi và H đang chơi ở slot 1. Tại T0 server giả **cắt** socket của tôi không khung đóng (host chết) và từ đó mọi socket tới đường
slot 1 bị **đóng 1012 ngay lúc mở**, cho tới T0 + 8 s (khôi phục xong). Sau đó đường slot 1 trả lời `[1,true]`, `cmd 100`
**không `lr`**, `cmd 104`; và lần đăng nhập đường sảnh kế tiếp mang thông báo `[5,{cmd:1,mgs:"Ván vừa rồi đã bị huỷ do sự cố máy
chủ. Tiền của bạn đã được hoàn lại đầy đủ."}]` sau `100` / `104`.

| Bước | Mong đợi | Dựa vào |
|---|---|---|
| 1 | trang đứng ở cảnh bàn; **một** lần thử nhanh sau 0,5–2,5 s, cùng URL của slot | GNRH:116-131 |
| 2 | lần thử đó bị 1012 trước `[1,true]` ⇒ chỉ còn vòng ping: thử lại **~10 s một lần** (5 s ping + 5 s chờ pong), cùng URL | GNRH:70-88; F36 |
| 3 | lần thử đầu tiên sau T0 + 8 s được trả lời; `cmd 100` không `lr` ⇒ client bỏ bàn về danh sách bàn và tự mở lại socket sảnh. Người chơi chờ tổng cộng **10–13 s** | TLFS:590-609; GPM:138-152; §5.8 |
| 4 | `cmd 1` của lần đăng nhập sảnh ⇒ toast ở danh sách bàn, **đọc được ≥ 2 s** | TVC:445; NV:51-92 |
| trong lúc chờ | bản thiết kế không nói trang hiện gì. **[ĐỌC THÊM]** mỗi lần thử lại đi qua `refreshInBackground()` ⇒ màn che chờ (`LoadingView`) bật; không gì tắt nó khi socket bị đóng sạch (chỉ `[1,…]` hoặc `onerror` mới tắt) ⇒ màn che đứng suốt lúc chờ | GNH:165-175; GPM:302-313, 606-608; GNH:82-89 |

- **Biến thể A2: trả `503` trước khi nâng cấp** thay vì đóng 1012 sau khi mở — mong đợi: cùng nhịp (§5.9: "cho cùng kết quả").
- **Biến thể B: giữ `LogIn` chờ** (nhận socket, trả pong, chưa trả `[1,…]` tới khi khôi phục xong) — mong đợi: lần thử nhanh
  được trả lời ngay khi khôi phục xong, người chơi về sớm hơn (§5.8: "sớm hơn ~5 s").
- **Đối chứng: giao thông báo trên đường của SLOT** (`cmd 1` ngay sau `cmd 100` không `lr`, cảnh bàn) ⇒ toast bị lần đổi cảnh
  giết (F31, F32): đọc được **ít hơn hẳn 2 s**.

### S8 — `[4,true,0,0,0,<câu>]` không ai xin (§5.12, §4.4)

| Ca | Server gửi | Mong đợi | Dựa vào |
|---|---|---|---|
| a — giữa ván, cảnh bàn | `[4,true,0,0,0,"Máy chủ vừa được nâng cấp. Mời bạn chọn bàn để chơi tiếp."]` | client rời **ngay** dù đang PLAYING; toast ở danh sách bàn ≥ 2 s | TLFS:536-544; F33 |
| b — cùng khung tới khi client **đã ở danh sách bàn** | sau `[3,true,…]` (chưa có `202`), gửi `[4,true,0,0,0,<câu>]` | client bị ném ra **sảnh chính**, không câu chữ nào | GPM:709-719 → BFS:162-164 → BFS:126-128; TVC không ghi đè; F34 |
| c — số đo | — | socket của slot còn mở **khoảng 1 s** sau khi client bắt đầu rời (tới khi `connectCardGameLobby` đóng nó, sau khi cảnh danh sách bàn nạp xong) | TLFS:295-303; GPM:138-152 |

- **Đối chứng (lý do của luật "gỡ gắn trước, gửi MỘT lần"): gửi khung đó HAI lần**, lần hai tới khi client đã ở danh sách bàn
  mà socket slot còn mở ⇒ client ra sảnh chính thay vì ở lại danh sách bàn.

### S9 — `reason 3` rồi một `202` hoặc một lần nối lại trong pha kết quả (§5.10, §5.12)

| Ca | Kịch bản | Mong đợi | Dựa vào |
|---|---|---|---|
| a — nền | giữa ván: `[4,true,0,0,3,<câu>]`; rồi `252`; không gì khác | sau `tfeg` client rời về danh sách bàn, toast hiện câu đó | TLFS:541-542, 993-1003 |
| b — có `202` trong pha kết quả | như a, nhưng 2 s sau `252` server gửi `202 gS:1` | việc rời **bị huỷ**: client ở lại bàn (`202` ⇒ `prepareNewGame` dừng mọi tween của node, kể cả đồng hồ kết ván) | TLFS:1474; F38 |
| c — có nối lại trong pha kết quả | như a, nhưng 1 s sau `252` socket rơi; server trả `[1,true]`, `100 lr`, và **giữ** câu trả lời JoinRoom tới sau khi đồng hồ kết ván cũ nổ | `[1,true]` xoá cờ (`initUI`), không dừng đồng hồ, không đặt lại `_state` ⇒ đồng hồ cũ nổ trên bàn trắng: client **không rời**; bật "Tự Động Sẵn Sàng" ⇒ gửi `cmd 5` trên socket mới **trước** `202`; nếu người chơi đã bấm "rời khi hết ván" ⇒ gửi `[4,"Simms",rid]` trên socket mới trước `202` | TLFS:491-510, 993-1003, 1470-1477; COP:110-123 |

- Đối chứng của b chính là a (cùng kịch bản, không có `202`): một bên rời, một bên ở lại.

### S10 — tab thứ hai khi đang ngồi (§5.9)

Tab A đang ngồi ở bàn (socket slot 1 gắn ghế). Mở tab B trong cùng trình duyệt (cùng `localStorage` ⇒ tự đăng nhập).

| Bước | Mong đợi | Dựa vào |
|---|---|---|
| 1 | B đăng nhập đường sảnh, nhận `cmd 100` có `lr` ⇒ tự mở danh sách bàn rồi `joinRoom` ⇒ đổi sang socket slot 1 ⇒ JoinRoom ⇒ server gắn ghế cho B, gỡ A **không báo gì** ⇒ B vào cảnh bàn | LVC:2179-2197; F35; §5.9 "socket mới luôn thắng" |
| 2 | A im: socket còn sống (ping / pong vẫn chạy), không khung bàn nào tới | §5.9 |
| 3 | một lệnh phòng từ A (chạm SẴN SÀNG ⇒ `cmd 5`) ⇒ server **đóng socket của A (1012)** ⇒ A nối lại sau 0,5–2,5 s, nhận `lr`, JoinRoom ⇒ A giành lại ghế; B im | §5.9; GNRH:116-131 |
| 4 | không ai bấm gì thì không có vòng giành qua lại | §5.9 |

- **[ĐỌC THÊM]** Trong trình duyệt thật, mở tab B là **ẩn** tab A, và quay lại A là sự kiện "tab hiện lại": lúc đó A tự chạy
  `handleBackGameFromInterupt` (TLFS:520-522) — đang chờ ⇒ A gửi `[4,"Simms",rid]` (rời phòng) từ socket **không gắn**; đang
  chơi ⇒ A tự đóng socket và nối lại ⇒ giành lại ghế **không cần bấm gì**. Thử cả với ẩn / hiện tab.
- **Đối chứng: server KHÔNG đóng socket của A khi A gửi lệnh** ⇒ mọi cú chạm ở A đều vô ích, ghế vẫn của B.

### S11 — cú BẮT ĐẦU bị server từ chối (§5.10; soát vòng 1 của lõi khung, FC-1)

*Thêm ngày 2026-10-10, sau vòng soát thứ nhất của P6.4a (`docs/soat/p6/rf1-core.md`, FC-1). Điều mong đợi dưới đây được viết và
commit **trước** lần chạy đầu tiên của `e2e/probes/s11.mjs`.*

Câu hỏi: người chơi chạm BẮT ĐẦU, client **tự ẩn nút ngay trong cú chạm** (TLFS:244-255) rồi mới gửi `cmd 5`. Nếu server từ chối
(công tắc game đang đóng, kho mã ván rỗng, lệnh giữ tiền bị từ chối, ván bị huỷ trước khi chia…) và chỉ trả một `cmd 1`, thì
trang của chủ bàn còn nút nào để bấm không? Lõi khung trả lời bằng cách **phát lại các `cmd 5`** của mọi ghế đang sẵn sàng cho
riêng chủ bàn, ngay sau `cmd 1` — vì "một `cmd 5` của người khác tới lúc mình là chủ bàn" là một trong ba lúc client xét lại nút
(TLFS:628-633 → `checkBeginButtonState`, TLFS:1460-1462; hai lúc kia: `203` gọi tên mình — TLFS:622, một ghế bị gỡ — TLFS:1456).

Bàn 4 ghế, **tôi (client thật) là chủ bàn** (người ngồi đầu tiên); G, K là khách do máy đóng.

| Ca | Server gửi | Mong đợi ở client | Dựa vào |
|---|---|---|---|
| a — **đối chứng**: từ chối chỉ bằng câu chữ | G sẵn sàng ⇒ BẮT ĐẦU hiện. Tôi chạm ⇒ client gửi đúng một `[5,"Simms",rid,{cmd:5}]`. Server trả **chỉ** `cmd 1 {mgs}` | toast hiện đúng câu; **BẮT ĐẦU ẩn và 2,5 s sau vẫn ẩn**; SẴN SÀNG không hiện (tôi là chủ bàn); biểu tượng sẵn sàng của G vẫn bật; WAITING; client không tự gửi gì ⇒ **không ai còn nút nào để bấm** | cú chạm ẩn nút (TLFS:254); `cmd 1` chỉ là toast (TLFS:790-792); không lúc nào trong ba lúc xét nút xảy ra |
| b — phát lại dấu sẵn sàng | từ trạng thái của a: `cmd 5 {G}` (dấu của G, lần nữa) | **BẮT ĐẦU hiện lại**; biểu tượng của G vẫn bật (nhận hai lần không hỏng); tôi không có biểu tượng sẵn sàng; chạm BẮT ĐẦU ⇒ đúng một `cmd 5`, nút tự ẩn | TLFS:628-633 |
| e — đường qua hộp hỏi | K ngồi xuống, **chưa** sẵn sàng. `cmd 5 {G}` ⇒ BẮT ĐẦU hiện. Tôi chạm ⇒ hộp "Có người chơi chưa sẵn sàng, bạn có muốn chơi không?" ⇒ đồng ý ⇒ `cmd 5`. Server trả `cmd 1`, rồi `cmd 5 {G}` | hộp hỏi ẩn nút y như cú chạm thẳng (TLFS:248-251); sau `cmd 1` + `cmd 5 {G}`: **BẮT ĐẦU hiện lại**; chạm lần nữa ⇒ lại ra hộp hỏi (K vẫn chưa sẵn sàng) | TLFS:244-255 |
| c — đúng như server sẽ gửi: một loạt | K sẵn sàng. Tôi chạm (không hộp hỏi: ai cũng sẵn sàng) ⇒ `cmd 5`. Server trả liền nhau `cmd 1`, `cmd 5 {G}`, `cmd 5 {K}` | TLFS nhận `1, 5, 5` theo thứ tự; toast hiện câu; **BẮT ĐẦU hiện lại**; cả hai biểu tượng bật. Chạm ⇒ `cmd 5`; server chia (`250`) ⇒ ván chạy bình thường: PLAYING, 13 lá, BẮT ĐẦU ẩn | như b; `250` ⇒ `startGame` |
| d — bàn 2 ghế | tôi là chủ bàn, G sẵn sàng; chạm ⇒ `cmd 5`; server trả `cmd 1`, `cmd 5 {G}` | như c: **BẮT ĐẦU hiện lại** (bàn 2 ghế chỉ khác ở `removePlayer` lúc đang chơi — TLFS:1449) | TLFS:628-633, 1449-1457 |
| g — "Tự Động Sẵn Sàng" của **chủ bàn**, tab ẩn | tôi là chủ bàn, bật công tắc, tab ẩn; server gửi một `202` (C của tôi). Rồi — vẫn ẩn — server chuyển quyền cho G: `203 {G}`, `202` | ở `202` thứ nhất client **không gửi gì** (chủ bàn không bao giờ tự gửi `cmd 5`: `prepareNewGame` chỉ gửi khi `!getIsHost()` và WAITING); ở `202` thứ hai — lúc này tôi là khách — client **tự gửi đúng một `cmd 5`** dù tab đang ẩn | TLFS:1470-1477; S2 đã ghi "tab ẩn + Tự Động Sẵn Sàng ⇒ `cmd 5` trả lời `202`" cho ghế khách |

- **Đối chứng** là ca a: cùng cú chạm, cùng `cmd 1`, không có phát lại ⇒ nút không trở lại. Nếu ở ca a nút **tự** trở lại thì
  phát lại là thừa; nếu ở ca b / c / d / e nút **không** trở lại thì cách sửa của FC-1 không đủ và phải dừng lại báo.
- **Ý nghĩa của ca g cho luật "còn sống" (FM-2):** trang của chủ bàn không bao giờ tự gửi `cmd 5`; một `cmd 5` tới từ trang ẩn chỉ
  có thể là của một ghế **khách** lúc trang nhận `202`. Nó chỉ thành "bắt đầu" khi quyền chủ bàn đổi sang ghế đó **trong lúc
  khung đang bay** — một cuộc đua ở phía server, không thử được ở client; luật "còn sống" vì thế áp cho cả chủ bàn, không ngoại lệ.

---

## 3. Kết quả — một bảng

Chạy ngày 2026-10-10 trên máy viết code (Windows Server 2019, Chromium 153 của Playwright 1.63, WebGL bằng phần mềm, 50–60 khung
hình/giây), server giả và trình duyệt cùng máy (độ trễ mạng ≈ 0). Mỗi phép thử chạy ở **cả hai bộ mã** (MessagePack và JSON);
không có khác biệt nào giữa hai bộ mã ở bất kỳ phép thử nào. Lượt ghi nhận cuối: `node e2e/probes/run.mjs` — 18 lượt (9 phép
thử × 2 bộ mã), 147 hành vi được ghi nhận mỗi bộ mã (294 lần kiểm), tất cả `AS RECORDED`, khoảng 30 phút.

| # | Thiết kế mong đợi | Đã thấy | Đối chứng (server giả cố ý sai) | Phán quyết |
|---|---|---|---|---|
| S1 | `203 → 202 → cmd 5` đưa mọi nút về đúng chỗ, cho ghế vẫn gắn và ghế vừa gắn lại | đúng ở cả năm ca a–e. **Sai ở một ca thiết kế cũng dựa vào (f):** chủ bàn CŨ còn ngồi (bị chuyển quyền vì ngồi im) vẫn thấy nút BẮT ĐẦU, đè lên nút SẴN SÀNG | bỏ `202` ⇒ nút SẴN SÀNG mất hẳn (khác). Bỏ phát lại `cmd 5` ⇒ không ai có biểu tượng sẵn sàng, BẮT ĐẦU bấm ra hộp hỏi (khác) | **đúng như mong đợi cho a–e; KHÁC ở ca f** |
| S2 | khe đổi cảnh < 1 s; hoạt ảnh chia 2,0–2,5 s; ping 5 s khi tab hiện; (tab ẩn: chưa có mong đợi) | khe **0,27–0,31 s**; chia tới thanh lượt đầu **1,94–1,97 s**; ping **5,02–5,05 s**; tab ẩn: **không gửi gì** — trừ `cmd 5` trả lời một `202` khi bật "Tự Động Sẵn Sàng" | (phép đo — không có đối chứng theo nghĩa sai / đúng; ba đường vào bàn cho ba kết quả khác nhau đúng như cấu trúc: qua danh sách bàn thì rơi khung, nối lại tại chỗ thì không) | **đúng như mong đợi; thêm một điều thiết kế chưa biết** (luật "còn sống" phải đếm ping, không đếm khung bất kỳ) |
| S3 | ghế không được chia nhận `202 gS:3`: thấy đồng hồ, "Bỏ", kết quả, không thấy lá; `202` sau pha kết quả đưa về bàn chờ | đúng. Thêm: nút SẴN SÀNG **vẫn hiện suốt ván** và bấm là gửi `cmd 5`; "Bỏ" chỉ hiện 0,75 s; ăn trắng thì người xem **không thấy gì cả**; ghế đã lộ danh tính thì không ẩn danh lại | không gửi `202 gS:3` ⇒ client ở WAITING, `252` thường bị coi là ăn trắng: không số tiền nào hiện (khác) | **đúng như mong đợi; ba điều thêm** |
| S4 | gỡ ghế cuối pha kết quả bằng `[4,true,0,0,0,câu]`: rời ngay, câu đọc được ≥ 2 s ở danh sách bàn | đúng, ván thường và ăn trắng: câu **đọc được 2,07–2,12 s** ở `scene_tableView` (trên màn hình 2,45–2,53 s), bắt đầu 0,52–0,57 s sau khi danh sách bàn hiện | `reason 3` lúc bàn chờ ⇒ client **không rời** (khác) | **đúng như mong đợi** |
| S5 | `cmd 100` có `lr` trỏ slot khác tới giữa bàn ⇒ client tự sang slot đó và bàn hiện lại | đúng, lúc chờ và giữa ván: bàn hiện lại sau ~0,1 s (cùng máy), hai JoinRoom trên socket mới | `lr.sid` không có trong `servers[]` ⇒ không gì xảy ra, một dòng console (khác) | **đúng như mong đợi** |
| S6 | (Caddy trên staging) | — | — | **không phải phép thử client — không chạy ở đây** |
| S7 | host chết: 1 lần thử nhanh, rồi ~10 s một lần; `100` không `lr` ⇒ về danh sách bàn; thông báo `cmd 1` trên đường sảnh đọc được ≥ 2 s; chờ 10–13 s | đúng cả chuỗi: thử nhanh sau 0,55–2,5 s, rồi cách nhau **9,99–10,02 s**; thông báo **đọc được 2,07–2,15 s** ở danh sách bàn; người chơi về tới danh sách bàn sau **12,5–13,3 s** (khôi phục 8 s). Trong lúc chờ bàn **trông như còn sống** | giao thông báo trên đường slot ⇒ chỉ đọc được 0,40–0,98 s, trên bàn trắng, không bao giờ ở danh sách bàn (khác) | **đúng như mong đợi**; con số chờ nằm ở mép trên của "10–13 s" (cộng 1,2–2,4 s client đổi cảnh) |
| S8 | `[4,true,0,0,0,câu]` giữa ván ⇒ rời ngay; cùng khung ở danh sách bàn ⇒ ra sảnh chính; socket slot còn mở ~1 s | (a) đúng; (b) đúng — và cả khi khung tới trong 0,3 s đầu sau `202` của JoinRoom; (c) socket slot còn mở **1,5–2,6 s**, và lệnh người chơi bấm trong lúc đó **vẫn được gửi** | khung ở danh sách bàn (b) chính là đối chứng của (a): một bên ở danh sách bàn có câu chữ, một bên ra sảnh chính không câu chữ. Riêng kịch bản "gửi HAI lần" thì **không** ra sảnh chính: khung thứ hai bị nuốt | **đúng như mong đợi; lý do nêu trong thiết kế cho luật "gửi một lần" phải viết lại** |
| S9 | `reason 3` + `202` trong pha kết quả ⇒ việc rời bị huỷ; đồng hồ kết ván cũ có thể gửi lệnh trên socket mới trước `202` | `202` chỉ **hoãn** việc rời sang cuối ván kế (cờ còn nguyên); nối lại thì huỷ hẳn. Đồng hồ cũ **có** gửi: `cmd 5` (bật Tự Động Sẵn Sàng) hoặc `[4]` (đã bấm rời-khi-hết-ván) trên socket mới, trước `202` | không có `202` (ca a) ⇒ client rời sau `tfeg` (khác với ca b) | **khác một chi tiết** ("huỷ" thật ra là "hoãn"); phần còn lại đúng |
| S10 | tab thứ hai tự vào bàn và giành ghế; tab đầu im; lệnh từ tab đầu ⇒ đóng 1012 ⇒ nó giành lại; không giành qua lại | đúng từng bước, không JoinRoom thừa nào trong ba quãng 12 s. Thêm: khi người chơi **đổi tab** (tab ẩn / hiện), tab được quay lại tự hành động — đang chờ thì tự gửi LeaveRoom, đang chơi thì tự nối lại và giành ghế không cần bấm | server không đóng socket không gắn ⇒ bấm ở tab cũ vô ích mãi (khác) | **đúng như mong đợi; thêm hành vi đổi tab** |

| S11 | (thêm sau vòng soát 1 của P6.4a) cú BẮT ĐẦU bị từ chối: chỉ `cmd 1` ⇒ chủ bàn hết nút; `cmd 1` rồi phát lại `cmd 5` của các ghế sẵn sàng ⇒ BẮT ĐẦU hiện lại | đúng ở cả sáu ca: nút hiện lại **73–85 ms** sau khi loạt khung được gửi (bàn 4 ghế, bàn 2 ghế, đường chạm thẳng và đường qua hộp hỏi); cú BẮT ĐẦU kế tiếp chia ván bình thường. Trang chủ bàn bật "Tự Động Sẵn Sàng", tab ẩn: **không gửi gì** ở `202`; cùng trang đó khi thành khách: tự gửi một `cmd 5` | chỉ `cmd 1`, không phát lại (ca a) ⇒ 2,5 s sau BẮT ĐẦU vẫn ẩn, không nút nào khác, client không tự gửi gì (khác) | **đúng như mong đợi** — cách sửa của FC-1 đủ, không cần vá client |

Không phép thử nào "không chạy được": client thật tới được bàn Tiến Lên với server giả ở cả hai bộ mã ngay từ lần đầu.

---

## 4. Từng phép thử

Thời gian tính bằng mili-giây; "trên dây" là đồng hồ của server giả, "trên trang" là đồng hồ của trang (cùng máy). Khoảng số là
giá trị nhỏ nhất – lớn nhất qua **năm tới bảy lượt** của mỗi phép thử còn giữ hiện vật (hai lượt chạy đủ cả bộ × hai bộ mã,
cộng lượt dựng cuối của từng phép thử). Hai lượt dựng sớm hơn trong ngày — hiện vật đã bị lượt sau ghi đè, số còn trong nhật
ký phiên làm việc — cho số rộng hơn ở đúng một chỗ: thời gian client đổi cảnh khi rời bàn; chỗ nào có thì ghi riêng, không
trộn vào khoảng. Hiện vật của một lượt (`wire.jsonl`
— mọi khung trên dây kèm thời gian; `http.jsonl`; `calls.json` — các lần gọi hàm của client; `samples.json` — mọi thay đổi trên
màn hình; `sockets.json`; `console.txt`; ảnh chụp ở các mốc) nằm trong thư mục hiện vật của lượt đó; chạy lại là có lại.

### S1 — `203 → 202 → cmd 5`

**Đã thấy** (bàn 4 ghế; cột giữa là các khung TLFS nhận, theo thứ tự, lấy từ hàm `handleMessage` của chính client):

| Ca | Khung TLFS nhận | Sau đó trên trang |
|---|---|---|
| e — chưa sẵn sàng, G thành chủ bàn | `200, 203, 202` | SẴN SÀNG hiện lại; chạm ⇒ `[5,"Simms",rid,{cmd:5}]`; nhận lại `cmd 5` ⇒ biểu tượng bật, nút ẩn |
| a — đã sẵn sàng, G thành chủ bàn | `200, 203, 202, 5` | SẴN SÀNG ẩn, biểu tượng của tôi BẬT, G có vương miện và không có biểu tượng sẵn sàng, không BẮT ĐẦU |
| b — đã sẵn sàng, TÔI thành chủ bàn, G sẵn sàng | `200, 203, 202, 5` | SẴN SÀNG ẩn, biểu tượng của tôi TẮT, tôi có vương miện, **BẮT ĐẦU hiện**; chạm ⇒ đúng một `cmd 5`, nút tự ẩn |
| c — vừa gắn lại (socket bị cắt lúc chờ) | `[1,true]` ⇒ `initUI`; `100 lr` ⇒ JoinRoom; rồi `202`, `5` (của G) | client tự mở lại đường slot (lần thử nhanh của nó); bàn trắng 16–48 ms rồi dựng lại; SẴN SÀNG hiện, biểu tượng của tôi tắt, của G bật; sẵn sàng lại được |
| d — vừa gắn lại, tôi là chủ bàn | như c | BẮT ĐẦU hiện lại sau `202` + `cmd 5` của G |
| "Tự Động Sẵn Sàng" | `200, 203, 202` rồi client **tự gửi** `cmd 5` | sẵn sàng không cần chạm. Bật công tắc lúc đang chờ thì **không** gửi gì — chỉ `202` kế mới kích |

**Ca f (thêm sau lượt chạy đầu; mong đợi viết trước khi chạy ca này): chủ bàn cũ còn ngồi.** Tôi là chủ bàn, G và K đã sẵn sàng
(BẮT ĐẦU đang hiện); server chuyển quyền sang G: `203 {G}`, `202`, `cmd 5 {K}`. Trên trang của tôi: G có vương miện, K có biểu
tượng sẵn sàng, nút SẴN SÀNG hiện — **và nút BẮT ĐẦU vẫn hiện, nằm đè lên nút SẴN SÀNG** (cùng toạ độ; người chơi chỉ thấy chữ
BẮT ĐẦU). Chạm vào: không gửi gì, hiện hộp "Có người chơi chưa sẵn sàng, bạn có muốn chơi không?" (vì G — chủ bàn mới — không
có biểu tượng sẵn sàng); bấm đồng ý ⇒ gửi `cmd 5` — với server đó là "một ghế thường sẵn sàng" — và khi nhận lại `cmd 5` của
mình thì cả hai nút ẩn. Lý do trong mã: `btn_begin` chỉ đổi trong `checkBeginButtonState` (chạy khi `203` gọi tên *mình*, khi
`cmd 5` của người khác tới *lúc mình là chủ bàn*, khi một ghế bị gỡ — TLFS:622, 631, 1456), trong cú bấm của chính nó, `initUI`
và `startGame`. `203` gọi tên người khác và `202` không đụng tới nó.
- Thứ làm nút đó tắt mà không cần nối lại hay chia bài: **bất kỳ `200 t=2` nào** — đã thử với `[5,{cmd:200,t:2,p:{uid:<một uid
  không ngồi ở bàn>}}]` gửi riêng cho chủ bàn cũ sau chuỗi: BẮT ĐẦU tắt, SẴN SÀNG còn, các ghế và biểu tượng của K không đổi.
  Đây là quan sát để người quyết có thêm một lựa chọn, không phải đề xuất thiết kế.

**Đối chứng.** (1) Bỏ `202` sau `203` (ca e): nút SẴN SÀNG ẩn và 2,5 s sau vẫn ẩn — client không còn cách nào sẵn sàng. (2) Bỏ
các `cmd 5` phát lại (ca b): G không có biểu tượng sẵn sàng; BẮT ĐẦU **vẫn hiện** — `203` gọi tên tôi đã bật nó lúc biểu tượng
của G còn đó, và `202` không tắt nó — nhưng bấm thì ra hộp hỏi thay vì gửi. Điều viết trước ở mục 2 ("BẮT ĐẦU không hiện") là
**sai**; kết quả đối chứng vẫn khác ca b (không biểu tượng, có hộp hỏi).

**Phán quyết:** chuỗi phát lại đúng như §5.10 mô tả cho mọi ghế **trừ chủ bàn cũ còn ngồi**.

**Hệ quả cho THIET-KE-P6:** F14; §5.10 đoạn "Chủ bàn" và dòng "Chủ bàn không bấm bắt đầu trong 15 s…" — mục 6, câu C1, C2.

### S2 — ba số đo

**Khe đổi cảnh.** Sau `202` trả lời JoinRoom, server giả gửi một khung chat (`cmd 102` — loại mà danh sách bàn bỏ) mỗi 25 ms.

| Đường vào bàn | Khung bị danh sách bàn bỏ | Khe trên dây: `202` → khung đầu tiên bàn giữ được | Trên trang: `202` tới TVC → tới TLFS / → bàn vẽ xong |
|---|---|---|---|
| ghế mới, từ danh sách bàn | 10–11 khung đầu | **285–313 ms** | 297–339 / 342–403 ms |
| tải lại trang giữa ván (sảnh → `lr` → danh sách bàn → bàn) | 9–11 khung đầu | **267–310 ms** | 281–311 / 330–363 ms |
| nối lại tại chỗ (đang ở cảnh bàn) | 0 | 0 (khung đầu, gửi sau 25–29 ms, được nhận) | — (`202` tới thẳng TLFS) |

- Không khung nào mất theo cách khác: mọi khung hoặc tới TVC (bị bỏ) hoặc tới TLFS (được giữ: TLFS tự xếp hàng tới khi `root`
  bật). Phần cố định của khe là lần mờ 0,25 s của chính client (TVC:395-397); phần còn lại (20–60 ms ở đây) là dựng cảnh.
- Tải lại trang giữa ván: từ lúc tải lại tới lúc JoinRoom tới server 10,7–13,5 s (tải lại cả client, trên máy này); ván được
  dựng lại đúng từ `202 re:1` — 13 lá của tôi, 12 lá úp bên kia, lá trên bàn, lượt của tôi với cả hai nút.
- **Trang chậm.** Lặp lại hai phép đo với mỗi khung hình của trang bị giữ thêm 25 rồi 45 ms (còn 25–26 và 16–17 khung
  hình/giây — **không phải số đo của máy nào**, chỉ để biết phần nào của con số là đồng hồ của client, phần nào là việc phải
  làm): khe trên dây 261–320 ms rồi **366–394 ms** (13–14 khung bị bỏ); bàn vẽ xong 357–388 rồi 457–464 ms sau khi `202` tới
  danh sách bàn; hoạt ảnh chia 2.002–2.025 rồi **2.051–2.083 ms**. Khe là lần mờ 0,25 s cộng vài khung hình: nó giãn theo
  nhịp khung hình chứ không theo sức máy. (Bộ bóp CPU của Chromium qua CDP — `Emulation.setCPUThrottlingRate` — lúc có tác
  dụng lúc không giữa các lần mở trình duyệt trên máy này nên không dùng làm phép kiểm.)

**Hoạt ảnh chia.** Từ lúc server gửi `250` tới lúc thanh đồng hồ lượt đầu bắt đầu chạy (`GameBaiPlayerView.startCountDown`):
**1.935–1.966 ms** qua 30 lần chia (bàn 2 và 4 ghế, mình đi đầu hay người khác đi đầu, hai bộ mã) — không phụ thuộc ai đi đầu.
Từ lúc TLFS nhận `250`: 1.925–1.953 ms.

**Ping.**
- Tab hiện (đang giữa ván): các ping cách nhau **5.017–5.050 ms** (30 khoảng).
- Tab ẩn giữa ván, 22 s: **0 khung** — không ping, không gì cả. Engine tự dừng (`cc.game.isPaused()` = true). Khung tới vẫn được
  xử (một `251` bỏ lượt gửi lúc tab ẩn: chữ "Bỏ" có ở ghế).
- Tab hiện lại giữa ván: client **tự đóng socket** (2–3 ms sau sự kiện) và nối lại: LogIn, `lr`, JoinRoom; không gửi LeaveRoom.
- Tab ẩn lúc đang chờ, bật "Tự Động Sẵn Sàng": 12 s không ping — nhưng một `202` gửi tới trong lúc đó làm tab ẩn **gửi `cmd 5`
  ngay**.
- Tab hiện lại lúc đang chờ: khung đầu tiên client gửi là `[4,"Simms",rid]` — tự rời bàn.
- Cách làm "tab ẩn": Chromium của Playwright không bao giờ ẩn một trang (đã thử headless cũ, headless mới, có cửa sổ; có và
  không có các cờ chống hạ nền; có và không có giả lập tiêu điểm) — phép thử đặt `document.hidden` rồi bắn đúng sự kiện
  `visibilitychange` của trình duyệt; phần còn lại do listener của chính engine làm. Thứ **không** tái hiện được: trình duyệt
  bóp timer của tab ẩn — chỉ có thể làm client ẩn chậm hơn nữa.

**Phán quyết:** ba con số nằm trong mong đợi; nhịp ping lúc tab ẩn là "không có".

**Hệ quả:** §5.3 (lề lượt đầu), §5.11 (quãng im lặng), §5.10 (luật "còn sống") — câu C3, C4, C5.

### S3 — ngồi xem

**Đã thấy** (bàn 4 ghế; H, G chơi; tôi ngồi, không được chia):

- **Ngồi từ trước lúc chia, chưa bấm SẴN SÀNG.** `202 gS:3` (không `re`) ⇒ VIEWING; H và G hết ẩn danh; không lá nào được vẽ,
  chưa có đồng hồ. **Nút SẴN SÀNG vẫn hiện** (đúng điều [ĐỌC THÊM] đoán); chạm giữa ván ⇒ client gửi `[5,"Simms",rid,{cmd:5}]`;
  server giả không dội lại thì trang không đổi gì.
- `251` đánh của H ⇒ đồng hồ sang G; không lá nào hiện trên bàn. `251` bỏ lượt của G ⇒ chữ "Bỏ" ở ghế G trong **741–788 ms**
  rồi tắt (với người xem, số đối thủ còn bài luôn là 0 nên mỗi lần bỏ lượt là một "vòng mới" — TLFS:1013-1038), đồng hồ sang H.
- `252` có `fP` ⇒ "+13K" ở ghế thắng, "-13K" ở ghế thua, tiền ở ghế theo `252`; sau **4.045–4.085 ms** (`tfeg` = 4.000) client
  tự về WAITING, SẴN SÀNG hiện.
- `202 gS:1` + phát lại `cmd 5` sau pha kết quả ⇒ bàn chờ, SẴN SÀNG hiện, biểu tượng của G bật. **Ghế đã lộ danh tính không ẩn
  danh lại** (cờ `isRemovedIgconito` của ghế chỉ mất khi ghế trống) — ở bàn 4 ghế, "ẩn danh" chỉ còn đúng tới ván đầu tiên một
  người chứng kiến.
- **Ngồi xuống giữa ván** (`202` của JoinRoom đã là `gS:3`): VIEWING, **không** có nút SẴN SÀNG; sau `252` + `tfeg` client tự
  hiện nút — trước mọi `202`.
- **Ăn trắng, có `202 gS:3` trước `252` không `fP`:** client về WAITING ngay và **không hiện gì**: không số tiền, không băng-rôn,
  `finishThisGame` không chạy (tay bài của người xem rỗng nên hoạt ảnh chia không có lá nào để kết thúc); tiền ở ghế vẫn là
  tiền trước ván ("500K" / "300K"). Chỉ `202` sau pha kết quả mới đổi tiền ở ghế ("526K" / "274K"). Nút SẴN SÀNG (hiện từ trước)
  vẫn hiện suốt.
- **Ăn trắng, chỉ có `252`** (không `202 gS:3`): như trên, và các ghế còn nguyên ẩn danh.

**Đối chứng** (không gửi `202 gS:3` lúc chia, ván thường): client ở WAITING suốt ván, ghế khác vẫn ẩn danh, đồng hồ vẫn chạy
theo `251`; `252` có `fP` bị coi là ăn trắng — `startGame` với 0 lá, không số tiền nào hiện ở ghế nào.

**Phán quyết:** đúng như mong đợi. Lối lùi của §9 ("không cho bắt đầu khi còn ghế chưa sẵn sàng") không cần.

**Hệ quả:** §5.10 — câu C6, C7.

### S4 — gỡ ghế ở cuối pha kết quả

**Đã thấy** (bàn 2 ghế, `tfeg` = 5.000):

| | Ván thường | Ăn trắng |
|---|---|---|
| `252` → client về WAITING, nút SẴN SÀNG hiện lại | 5.039–5.100 ms | kết quả hiện sau 1.951–1.957 ms (client tự chạy hoạt ảnh chia), SẴN SÀNG hiện lại sau **8.983–9.111 ms** |
| pha kết quả phía server (§5.3) | `tfeg` + 1.500 = 6.500 ms ⇒ dư ~1,4 s | `tfeg` + 6.000 = 11.000 ms ⇒ dư ~1,9 s |
| `[4,true,0,0,0,câu]` → TLFS nhận | 1–15 ms | 1–18 ms |
| → cảnh danh sách bàn hiện | 1,2–1,6 s (bộ nạp của client; xem S8) | 1,3–1,8 s |
| danh sách bàn hiện → toast bật | 528–571 ms | 524–569 ms |
| toast trên màn hình / **đọc được** | 2.482–2.512 / **2.070–2.115 ms**, chỉ ở `scene_tableView` | 2.445–2.528 / **2.079–2.103 ms** |
| client đóng socket slot | sau 1,5–1,9 s | sau 1,6–2,0 s |
| client gửi gì | `310` (trên socket slot), rồi LogIn + `300` trên đường sảnh; **không** `[4]`, không `[3]` | như bên |

- Trong ván ăn trắng client ở **WAITING suốt** (không bao giờ PLAYING).
- Chữ "Cóng" ở ghế thua chỉ hiện **748–799 ms**: `finishThisGame` hẹn tắt chữ ở ghế sau 0,75 s (TLFS:896) ngay trước khi bật
  chữ "Cóng" (TLFS:1010), và lệnh hẹn đó không bị huỷ.
- Một lượt dựng sớm hơn trong ngày: danh sách bàn hiện sau 3,1 s (thay vì 1,2–1,8 s); toast vẫn bật 0,56 s sau đó và đọc được
  đủ 2 s — câu chữ không phụ thuộc thời gian đổi cảnh.

**Đối chứng:** `[4,true,0,0,3,câu]` lúc bàn đang chờ ⇒ 3,5 s sau client vẫn ở bàn, WAITING, cờ `forceKick` bật, không toast,
không gửi gì. (Câu chữ của khung đó vẫn được cất — nó thành toast của lần kế tiếp danh sách bàn được nạp, bất kể vì sao: đọc
được 2,09 s ở lượt đối chứng.)

**Phán quyết:** đúng như mong đợi. Lối lùi ("giao câu chữ bằng thông báo ở lần đăng nhập sảnh") không cần.

**Hệ quả:** không câu nào của §5.10 / §5.12 phải đổi; ghi số đo vào F33 — câu C8.

### S5 — `lr` trỏ slot khác tới giữa bàn

**Đã thấy:** `[5,{cmd:100,…,lr:{rid,sid:2,gid:1}}]` gửi trên socket slot 1 ⇒ client đóng socket slot 1 (sau 1–25 ms), mở đường
slot 2 cùng token, LogIn, và gửi **hai** JoinRoom cho đúng `rid` đó (một lúc `[1,true]`, một lúc `cmd 100` của slot 2 mang `lr`);
mỗi JoinRoom được trả `[3,true,0,rid,""]` + `202`.
- Lúc chờ: bàn hiện lại sau 12–106 ms (bàn trắng 2–37 ms); nhãn bàn đổi từ "Bàn: 1‹rid›" sang "Bàn: 2‹rid›"; nút SẴN SÀNG chạy
  trên slot 2.
- Giữa ván: bàn hiện lại sau 37–124 ms (trắng 2–20 ms) từ `202 re:1` (nhận hai lần): PLAYING, 13 lá của tôi (một lần, không
  nhân đôi), 12 lá úp bên kia, lá trên bàn, lượt của tôi với cả hai nút; BỎ LƯỢT gửi `254` trên slot 2.

**Đối chứng:** `lr.sid` = 7 (không có trong `servers[]`) ⇒ 3 s sau socket slot 1 còn mở, bàn còn nguyên, không gửi gì; console:
`kushi no server found!: 1 7`.

**Phán quyết:** đúng như mong đợi — "bàn tự theo sang màu mới" làm được bằng chính cơ chế này.

**Hệ quả:** §4.4 — câu C9.

### S7 — host chết giữa ván

**Đã thấy** (T0 = lúc socket bị cắt không khung đóng; trang đọc mã 1006):

| Biến thể | Các lần client mở lại đường slot (ms sau T0) | Được trả lời | Danh sách bàn hiện | Thông báo **đọc được** |
|---|---|---|---|---|
| đóng 1012 ngay lúc mở, khôi phục xong lúc 8 s | lần 1: 550–1.342 (trang đọc **1012**); lần 2: +10.008–10.019 | 10,6–11,4 s | **12,5–13,3 s** | **2.069–2.145 ms** |
| đóng 1012 suốt 26 s | lần 1: 994–2.409; rồi ba lần cách nhau 9.987–10.016 | 31,0–32,5 s | 32,8–34,0 s | 2.086–2.112 ms |
| trả 503 trước khi nâng cấp, 16 s | lần 1: 583–2.374 (trang đọc **1006**, socket không mở); rồi hai lần cách nhau 9.993–10.020 | 20,6–22,4 s | 22,1–24,0 s | 2.099–2.119 ms |
| giữ LogIn chờ, khôi phục xong lúc 8 s | 1.042–2.392 — **một** socket, mở suốt, ping của nó được trả lời | **8,00–8,01 s** | **9,4–10,4 s** | 2.081–2.133 ms |
| giữ LogIn chờ 26 s | 832–2.216 — vẫn **một** socket, không lần thử nào khác | 26,00–26,01 s | 27,3–27,6 s | 2.094–2.116 ms |

- **Nhịp thử lại:** đúng một lần thử nhanh 0,55–2,5 s sau khi rớt (34 lần đo); bị đóng trước `[1,true]` thì các lần sau cách
  nhau **9.987–10.020 ms** (42 khoảng), cùng đường của slot. 503 và 1012 cho cùng nhịp. Được trả lời rồi, client rời bàn sau
  2–47 ms (`cmd 100` không `lr` ⇒ `backToTableList`), danh sách bàn hiện sau đó 1,2–2,4 s, client tự đăng nhập đường sảnh
  0,28–0,40 s sau nữa, và thông báo bật 0,36–0,54 s sau khi danh sách bàn hiện.
- **Trong lúc chờ trang hiện gì:** cảnh bàn, **y như đang chơi** — PLAYING, 13 lá, đồng hồ lượt của tôi vẫn chạy, nút ĐÁNH BÀI
  hiện. **Không có màn che, không có chữ nào**: màn che chờ chỉ nháy 14–35 ms ở vài lần thử lại (điều [ĐỌC THÊM] đoán — "màn che
  đứng suốt" — là sai). Người chơi chọn lá 10♣ rồi bấm ĐÁNH BÀI lúc T0 + 4 s: không khung nào được gửi (socket đã đóng, client
  bỏ im lặng), không toast, lá vẫn trên tay.
- **Sau `[1,true]`:** `initUI` xoá trắng bàn; người chơi nhìn **bàn trắng 1,2–2,4 s** (bộ nạp của client chuẩn bị cảnh danh
  sách bàn) rồi mới tới danh sách bàn.
- **Thông báo:** `cmd 1` xếp sau `100` / `104` của lần đăng nhập sảnh ⇒ toast ở `scene_tableView`, trên màn hình 2,41–2,49 s,
  đọc được 2,07–2,15 s — không lần đổi cảnh nào cắt nó.
- **Lối lùi cũng chạy:** thông báo là `mgs` của `cmd 313` đầu tiên ⇒ toast ở danh sách bàn, đọc được 2.091–2.125 ms, màn che tắt.
- Một lượt dựng sớm hơn trong ngày (biến thể đầu): được trả lời lúc 11,7 s như thường nhưng danh sách bàn tới **15,7 s** mới
  hiện — bốn giây đổi cảnh thay vì 1,2–2,4 s. Phép kiểm của biến thể này cho phép tới 16 s.

**Đối chứng** (thông báo là `cmd 1` trên đường **slot**, ngay sau `cmd 100` không `lr`): toast hiện trên **bàn trắng** (cảnh
`tlmn`), trên màn hình 1.277–1.514 ms, đọc được **401–980 ms**, rồi bị lần đổi cảnh xoá; không bao giờ hiện ở danh sách bàn. Nó
sống đúng bằng thời gian bộ nạp của client cần để đổi cảnh, trừ đi lúc màn hình đã mờ — tức không có gì để dựa vào.

**Phán quyết:** cả chuỗi bốn mắt xích của §5.8 đúng như mong đợi. Con số chờ "10–13 s" của thiết kế là lúc **được trả lời**
(10,6–11,4 s); tới lúc người chơi thấy danh sách bàn phải cộng 1,2–2,4 s đổi cảnh (có lượt 4 s).

**Hệ quả:** §5.8, §5.9, §7 — câu C10, C11, C12.

### S8 — `[4,true,0,0,0,câu]` không ai xin

**(a) Giữa ván.** TLFS nhận khung (PLAYING) ⇒ rời ngay: không LeaveRoom, không nối lại; cảnh kế là danh sách bàn; câu chữ là toast
ở danh sách bàn, đọc được 2.098–2.125 ms.

**(c) Socket của slot và quãng "đang rời"** (gom 54 lần rời của S4, S7, S8 trong các lượt còn giữ hiện vật):

| Mốc (ms sau khi khung được gửi; với S7: sau khi client quyết định rời) | |
|---|---|
| TLFS nhận, gọi `backToTableList` | 0–19 |
| màn hình bắt đầu mờ — tới lúc đó **bàn vẫn hiện nguyên, nút vẫn bấm được** | 817–1.402 |
| cảnh danh sách bàn hiện | 1.225–2.368 |
| client gửi `310` — **trên socket slot** | ngay khi danh sách bàn hiện |
| client đóng socket slot, mở socket sảnh | **1.524–2.639** (0,26–0,32 s sau khi danh sách bàn hiện) |

- Người chơi đã chọn lá, khung tới, rồi bấm ĐÁNH BÀI: **`[5,"Simms",rid,{cmd:253,cs:[37]}]` được gửi trên socket slot** — cho
  một ghế đã bị gỡ.
- Hai lượt dựng sớm hơn trong ngày chậm hơn hẳn ở đúng quãng này (cùng máy, không mạng; một lần rời của S4, một của S7): danh
  sách bàn hiện sau 3,1 và 4,0 s (ở lượt sau, màn hình tới 3,5 s mới bắt đầu mờ), socket slot đóng sau **3,5 và 4,3 s**. Quãng
  "đang rời" là việc của bộ nạp cảnh của client, không phải một đồng hồ: đừng coi 2,6 s là trần.

**(b) Khung tới khi client đang ở danh sách bàn.** Server trả `[3,true,0,rid,""]` rồi `[4,true,0,0,0,câu]` (không `202`): TVC nhận
(không có handler riêng) ⇒ `BaseFullScreenGameView.leaveRoom` ⇒ client ra **sảnh chính** (cảnh `game`); câu chữ không bao giờ hiện.
- Sảnh mà nó rơi vào **vẫn chạy trên socket của slot**: client gửi `[2,"Simms"]` rồi `[1,…]` (đăng nhập lại) ngay trên đường
  `/ws/cardgame-s1`, không mở đường sảnh; từ đó `300` và `313` cũng đi trên đường slot, và JoinRoom đi luôn trên socket đó (vì
  `ri.sid` bằng `serverId` hiện tại).

**(b2) Cùng khung, 100 ms sau `202` của một JoinRoom** (ghế vừa ngồi đã bị gỡ; client còn ở danh sách bàn, đang mờ dần để sang
bàn): TVC nhận ⇒ ra **sảnh chính**, câu chữ không hiện, cảnh bàn không bao giờ được mở.

**Kịch bản "gửi HAI lần"** (khung thứ hai tới 1,2–2,3 s sau khung thứ nhất, lúc client vừa sang danh sách bàn mà socket slot
còn mở — điều mục 2 đoán sẽ ném client ra sảnh chính): TVC **có** nhận khung thứ hai và **có** gọi `leaveRoom`, nhưng **không gì
xảy ra**: bộ nạp của client còn bận với lần đổi cảnh, yêu cầu về sảnh bị gác lại (LVC:596-601) rồi bị bỏ — client ở lại danh
sách bàn và câu chữ vẫn đọc được 2,07–2,13 s. Lần rời bàn kế tiếp cũng về danh sách bàn như thường. Cửa sổ "đã ở danh sách
bàn, socket slot còn mở, bộ nạp đã rảnh" gần như bằng 0: client đóng socket slot đúng lúc bộ nạp rảnh.

**Đối chứng:** (b) và (b2) là đối chứng của (a) — cùng một khung, khác chỗ client đang đứng: ở bàn ⇒ danh sách bàn + câu chữ; ở
danh sách bàn ⇒ sảnh chính, không câu chữ.

**Phán quyết:** (a), (b) đúng như mong đợi; (c) dài hơn mong đợi (1,5–2,6 s, có lượt 4,3 s, thay vì ~1 s) và trong lúc đó lệnh
vẫn tới server.

**Hệ quả:** §5.10 (pha kết quả), §5.11, F34, và câu "còn mở khoảng 1 s" — câu C13, C14, C15.

### S9 — `reason 3`, và đồng hồ kết ván cũ

**Đã thấy** (bàn 2 ghế, `tfeg` = 5.000):

- **a.** `[4,true,0,0,3,câu]` giữa ván: không gì đổi trên trang (PLAYING, không toast, không gửi gì), chỉ cờ `forceKick` bật.
  Sau `252`: client tự rời sau **5.018–5.050 ms**, về danh sách bàn, câu chữ là toast (đọc được 2,09–2,12 s). **Client rời mà
  không gửi LeaveRoom** — server không được báo. Lần đăng nhập sảnh ngay sau đó server giả (còn giữ ghế) gửi `cmd 100` có `lr`,
  và ở cảnh danh sách bàn client **bỏ qua** `lr` (không JoinRoom) — đúng F26.
- **b.** Như a, thêm `202 gS:1` 2 s sau `252`: hết pha kết quả client **không rời** (2,5 s sau vẫn ở bàn, WAITING, SẴN SÀNG
  hiện) — nhưng **cờ `forceKick` vẫn bật**. Chơi tiếp một ván: `tfeg` sau `252` của ván đó (5.017–5.043 ms) client rời, lại
  không gửi LeaveRoom. Việc rời bị **hoãn một ván**, không bị huỷ.
- **b2.** Như a, nhưng 1 s sau `252` socket rơi và JoinRoom được trả lời ngay: `[1,true]` xoá cờ, `202` dừng đồng hồ ⇒ client ở
  lại bàn, `forceKick` tắt; ván kế kết thúc nó vẫn ở lại. Nối lại thì việc rời bị **huỷ hẳn**.
- **c. Nối lại trong pha kết quả, câu trả lời JoinRoom bị giữ quá lúc đồng hồ cũ nổ.** Socket rơi 1 s sau `252`; client nối lại,
  gửi LogIn rồi JoinRoom (1,8–3,6 s sau `252`). Đồng hồ kết ván cũ nổ lúc 5.010–5.043 ms sau `252` — **trên bàn đã bị xoá trắng**:
  - đã nhận `reason 3` giữa ván (ca "như a" của mục 2): `[1,true]` đã xoá cờ ⇒ đồng hồ cũ **không rời**, chạy
    `prepareNewGame`; không gửi gì ngoài LogIn và JoinRoom;
  - không cờ nào: như trên — WAITING, **nút SẴN SÀNG hiện trên một bàn không có ai**. Chạm nút đó ⇒ `[5,"Simms",rid,{cmd:5}]`
    trên socket mới, **trước mọi `202`**;
  - bật "Tự Động Sẵn Sàng": đồng hồ cũ **tự gửi** `cmd 5` trên socket mới trước `202` (client gửi: LogIn, JoinRoom, `cmd 5`);
  - người chơi đã bấm rời giữa ván (toast "Bạn sẽ rời phòng khi kết thúc ván.", không gửi gì lúc bấm): đồng hồ cũ gửi
    **`[4,"Simms",rid]`** trên socket mới trước `202` (LogIn, JoinRoom, LeaveRoom); trả `[4,true,0,0,0,""]` ⇒ client về danh sách bàn.

**Đối chứng:** a là đối chứng của b (cùng khung, không có `202`): a rời sau `tfeg`, b ở lại.

**Phán quyết:** quyết định "không dùng `reason 3`" đứng vững, với lý do còn mạnh hơn bản thiết kế nêu: một `202` không huỷ việc
rời mà đẩy nó **sang cuối ván sau**, và client rời mà không báo server. Điều §5.12 lo (đồng hồ cũ gửi lệnh rời từ socket chưa
gắn) là có thật; và cùng đường đó còn có `cmd 5`.

**Hệ quả:** F38, §5.9, §5.12 — câu C16, C17.

### S10 — tab thứ hai

**Đã thấy** (bàn 4 ghế):

1. **Hai cửa sổ cạnh nhau (không tab nào bị ẩn), bàn đang chờ.** Tab B mở lúc A đang ngồi: B đi `web → game → scene_tableView →
   tlmn` không cần chạm gì — lần đăng nhập sảnh nhận `cmd 100` có `lr`, mở danh sách bàn, đổi sang đường slot, JoinRoom. Ghế
   thành của socket B; socket A còn mở và không nhận khung nào. Một người khác ngồi xuống: B thấy, **A không thấy** (bàn của A
   đứng hình), A vẫn ping đều; 12 s không ai gửi JoinRoom.
   - Chạm SẴN SÀNG ở A ⇒ `cmd 5` trên socket không gắn ⇒ server giả đóng 1012 (trang A đọc **1012**) ⇒ A nối lại, nhận `lr`,
     JoinRoom, giữ ghế: 1,9–2,4 s sau cú chạm, bàn của A đúng với hiện tại. **Cú chạm đó mất**: A chưa sẵn sàng, nút SẴN SÀNG
     hiện lại. Từ đó B là bên im: 12 s không JoinRoom nào.
2. **Một cửa sổ, đổi tab, bàn đang chờ.** Người chơi đang xem A (B ẩn) rồi sang B: B — không gắn, WAITING — **tự gửi
   `[4,"Simms",rid]`**. Server giả trả `[4,true,0,0,0,""]` (ghế là của socket khác — §5.12, không đụng ghế) ⇒ B về danh sách bàn.
   Bấm ô mức cược ở đó ⇒ `313` ⇒ JoinRoom với số bể ⇒ ghế thành của B.
3. **Đổi tab giữa ván, sang tab chưa từng thấy ván đó.** Ghế của B, đang chơi; A ẩn, bàn của A đứng ở lúc chờ. Người chơi sang
   A: A — WAITING theo mắt nó — **gửi `[4,"Simms",rid]` dù ghế đang trong ván**; trả `[4,true,0,0,0,""]` ⇒ A về danh sách bàn;
   ghế và ván vẫn của B (đang ẩn). Bấm ô ⇒ JoinRoom ⇒ `202 re:1` qua danh sách bàn ⇒ A vào đúng ván: PLAYING, 13 lá, lá trên
   bàn, lượt của mình.
4. **Đổi tab giữa ván, sang tab đang trong ván.** Ghế của A; B ẩn, PLAYING theo mắt nó. Người chơi sang B: B **tự đóng socket
   và nối lại** — LogIn, `lr`, JoinRoom, `202 re:1` — sau 41–127 ms ghế là của B, **không cần chạm gì**. A (ẩn) 12 s không gửi
   một khung nào.

**Đối chứng** (server giả không đóng socket không gắn khi nó gửi lệnh): chạm SẴN SÀNG ở tab không gắn ⇒ `cmd 5` đi, không gì
trở lại; 4 s sau tab đó vẫn đứng hình, chưa sẵn sàng, ghế vẫn của tab kia.

**Phán quyết:** đúng như mong đợi; lối lùi ("từ chối `lr` ở đường sảnh khi ghế đang có socket gắn") không cần.

**Hệ quả:** §5.9 đoạn "Hai tab", dòng "Người chơi mở tab thứ hai…" của §7 — câu C18.

### S11 — cú BẮT ĐẦU bị từ chối

*Chạy ngày 2026-10-10, nhánh `p6/frame-core-r1`, cùng bản build client (`9d4f89c7`), ba lượt (MessagePack ×2, JSON ×1): 15 hành
vi mỗi lượt, tất cả `AS RECORDED` ngay từ lần chạy đầu — không điều mong đợi nào ở mục 2 phải sửa.*

**Đã thấy** (tôi — client thật — là chủ bàn; G, K là khách do máy đóng):

| Ca | Khung TLFS nhận | Trên trang |
|---|---|---|
| a — **đối chứng**: chỉ `cmd 1` | `1` | chạm BẮT ĐẦU ⇒ đúng một `[5,"Simms",rid,{cmd:5}]`, **nút ẩn ngay** (trước khi server trả lời). Toast hiện câu "Game đang tạm dừng để bảo trì…". 2,5 s sau: BẮT ĐẦU **vẫn ẩn**, SẴN SÀNG không hiện, G vẫn có biểu tượng sẵn sàng, WAITING, client không tự gửi khung nào. **Không ai ở bàn còn nút nào để bấm** |
| b — phát lại dấu của G | `5` | **BẮT ĐẦU hiện lại**; biểu tượng của G vẫn bật (nhận lần thứ hai không đổi gì); tôi không có biểu tượng sẵn sàng. Chạm ⇒ đúng một `cmd 5`, nút ẩn |
| e — qua hộp hỏi (K ngồi, chưa sẵn sàng) | `1, 5` | chạm ⇒ hộp "Có người chơi chưa sẵn sàng, bạn có muốn chơi không?", chưa gửi gì; đồng ý ⇒ một `cmd 5`, nút ẩn. Sau `cmd 1` + `cmd 5 {G}`: **BẮT ĐẦU hiện lại**, K vẫn chưa sẵn sàng; chạm lần nữa ⇒ lại ra hộp hỏi, không gửi gì |
| c — một loạt, hai dấu | `1, 5, 5` | toast hiện "Hệ thống đang bận, vui lòng thử lại."; **BẮT ĐẦU hiện lại 73–85 ms sau khi loạt khung được gửi** (thăm 50 ms một lần); cả G và K có biểu tượng. Chạm ⇒ một `cmd 5`; server giả chia (`250`) ⇒ PLAYING, 13 lá, BẮT ĐẦU ẩn, nút đánh bài hiện — một ván như mọi ván |
| d — bàn 2 ghế | `1, 5` | như c: **BẮT ĐẦU hiện lại** |
| g — chủ bàn, "Tự Động Sẵn Sàng" bật, tab ẩn | `202, 5` rồi `203, 202, 5` | `202` thứ nhất (C của tôi, kèm phát lại dấu của G): engine đang dừng, khung vẫn được nhận, **không gửi gì** trong 2,5 s. Server chuyển quyền cho G (`203 {G}`, `202`): cùng trang đó — giờ là khách, vẫn ẩn — **tự gửi đúng một `cmd 5`**; khung `5` cuối là tiếng vọng của chính nó |

**Đối chứng** là ca a (cùng cú chạm, cùng `cmd 1`, không phát lại): nút không trở lại. Ca b bắt đầu từ đúng trạng thái đó và
chỉ thêm một khung `cmd 5 {G}`: nút trở lại. Phép thử phân biệt được hai cách trả lời của server.

**Phán quyết:** đúng như mong đợi. Client thật **có** đưa nút BẮT ĐẦU trở lại khi chủ bàn nhận lại dấu sẵn sàng của ghế khác
sau một lần bị từ chối — ở bàn 4 ghế và 2 ghế, đường chạm thẳng và đường qua hộp hỏi. Cách sửa của FC-1 (phát lại `cmd 5` cho
chủ bàn sau **mọi** lần từ chối bắt đầu mà bàn còn chờ) đủ; không cần vá client, bản vá 6.4 không thêm việc.

**Điều phép thử KHÔNG nói:**
- Từ chối mà **không còn ghế nào sẵn sàng** (ghế sẵn sàng cuối cùng vừa rớt / vừa rời): không có dấu nào để phát lại, nút ở lại
  trạng thái ẩn — đúng, vì chưa ai sẵn sàng thì chưa có gì để bắt đầu; ghế kế tiếp sẵn sàng (`cmd 5`) sẽ bật nút.
- Một ghế **sẵn sàng nhưng im** (tab ẩn, bật "Tự Động Sẵn Sàng": không ping — S2): luật "còn sống" không chia cho nó; chủ bàn
  đọc "Chưa có người chơi nào sẵn sàng." rồi nhận lại dấu của chính ghế đó ⇒ BẮT ĐẦU hiện lại, bấm lại vẫn bị từ chối cho
  tới khi ghế kia ping lại hoặc bị gỡ. Trang không kẹt, nhưng chủ bàn thấy một ghế "sẵn sàng" mà không bắt đầu được: việc
  của luật gỡ ghế im lặng ở P6.4b.

**Hệ quả cho THIET-KE-P6:** §5.10 "Bắt đầu bị từ chối" (phát lại sau mọi lần từ chối), kiểm V14 (mô hình trang có thêm hành
động "bắt đầu bị từ chối"), §9 (dòng S11), §12.

### (không có S12) — `cmd 5` của một trang im không được dội lại: điều đã ĐỌC trong mã client

Lô sửa thứ hai của lõi khung (vòng soát FC2-2) làm máy chủ **bỏ, không dội** `cmd 5` của một lần gắn không ping trong
12 s. Một phép thử S12 trên client thật đã được dự tính rồi **bị cắt** theo chỉ thị tiết chế của chủ dự án (2026-10-10);
dưới đây là điều **đọc** được ở `TienLenFullScreenGameView.ts` (bản client đang chạy), chưa được một phép thử nào ghi nhận
— trừ hai dòng cuối, đã có ở S2 và S11:

| Hỏi | Đọc được | Ở đâu |
|---|---|---|
| Bấm SẴN SÀNG mà không có dấu dội về: nút còn không? | **Còn.** Cú chạm chỉ gửi lệnh; nút chỉ tự ẩn khi `cmd 5` mang **chính uid của mình** tới | TLFS:256-258 (`btn_ready` → `sendReady()`), TLFS:628-633 (`setReadyForPlayer`: `isMe(e) && (btn_ready.active = false)`) |
| Trang bật "Tự Động Sẵn Sàng" nhận một `202` lúc bàn chờ | gửi thẳng `cmd 5`, **không** vẽ nút; không được dội ⇒ không dấu, không nút, cho tới `202` kế — lúc đó nó gửi lại | TLFS:1470-1477 (`prepareNewGame`), gọi ở mỗi `202` (TLFS:699) và khi màn kết quả hết (TLFS:1002) |
| Tab ẩn được mở lại | bàn đang chờ ⇒ client **tự rời bàn** (gửi LeaveRoom); đang trong ván ⇒ nối lại (socket mới) | TLFS:520-522 (`handleBackGameFromInterupt`), TLFS:532-534 (`forceRefresh`); S2 đã ghi nhận khung đầu tiên là `[4]` |
| Trang ẩn bật "Tự Động Sẵn Sàng" có gửi `cmd 5` sau `202` không; chủ bàn thì sao | khách: có, một lệnh mỗi `202`; chủ bàn: không bao giờ | S11-g (đã chạy) |

Hệ quả cho thiết kế (§5.10): không vòng lặp (mỗi `202` đúng một `cmd 5`, bị bỏ); trang im không bao giờ "ping lại trên
cùng lần gắn" với client này — mở lại tab là rời bàn hoặc nối lại. Nếu một bản client sau đổi một trong ba dòng đầu,
không phép thử nào hiện có báo `CHANGED` cho nó: đó là việc của S12 khi được làm.

---

## 5. Các số đo được yêu cầu — gom một chỗ

| Số đo | Kết quả |
|---|---|
| S2 — khe danh sách bàn → bàn | khung gửi trong **267–313 ms** đầu sau `202` bị bỏ (9–11 khung cách nhau 25 ms); bàn vẽ xong 330–403 ms sau khi `202` tới danh sách bàn. Trang chậm còn 25 / 16 khung hình/giây: khe 261–320 / 366–394 ms, vẽ xong 357–388 / 457–464 ms. Nối lại tại chỗ: không có khe |
| S2 — hoạt ảnh chia → thanh lượt đầu | **1.935–1.966 ms** từ lúc gửi `250` (30 lần chia; 2 / 4 ghế; ai đi đầu cũng vậy; hai bộ mã). Trang chậm còn 25 / 16 khung hình/giây: 2.002–2.025 / 2.051–2.083 ms |
| S2 — nhịp ping, tab hiện | **5.017–5.050 ms** giữa hai ping (30 khoảng) |
| S2 — nhịp ping, tab ẩn | **không có ping** (0 khung trong 22 s). Thứ duy nhất một tab ẩn gửi: `cmd 5` trả lời một `202` khi bật "Tự Động Sẵn Sàng" |
| S4 — câu chữ của `[4,true,0,0,0,câu]` cuối pha kết quả | đọc được **2.070–2.115 ms** (trên màn hình 2.445–2.528 ms), ở `scene_tableView`, bật 524–571 ms sau khi cảnh đó hiện; ván thường và ăn trắng như nhau |
| S7 — thông báo `cmd 1` ở lần đăng nhập sảnh kế | đọc được **2.069–2.145 ms** (trên màn hình 2.411–2.488 ms), ở `scene_tableView` |
| S7 — cùng thông báo trên đường slot (đối chứng) | đọc được **401–980 ms** (trên màn hình 1.277–1.514 ms), ở `tlmn` (bàn trắng); bằng thời gian client đổi cảnh trừ đi lúc màn hình mờ |
| S7 — thông báo là `mgs` của `313` (lối lùi) | đọc được **2.091–2.125 ms**, ở `scene_tableView` |
| S7 — nhịp thử lại sau 1012 trước `[1,true]` | một lần thử nhanh **0,55–2,5 s** sau khi rớt; rồi **9.987–10.020 ms** một lần (42 khoảng), cùng URL; `503` trước nâng cấp: cùng nhịp |
| S7 — người chơi chờ (khôi phục 8 s) | đóng 1012: được trả lời sau 10,6–11,4 s, tới danh sách bàn sau **12,5–13,3 s** (một lượt dựng: 15,7 s); giữ LogIn: trả lời lúc 8,00–8,01 s, danh sách bàn sau **9,4–10,4 s** |
| S8 — câu chữ của khung không ai xin, giữa ván | đọc được **2.098–2.125 ms**, ở `scene_tableView` |
| S8 — socket slot còn mở sau khi client bắt đầu rời | **1,5–2,6 s** qua 54 lần rời (hai lượt dựng: 3,5 và 4,3 s); bàn còn hiện nguyên 0,8–1,4 s đầu; lệnh bấm trong lúc đó vẫn được gửi |

---

## 6. Những câu của `docs/THIET-KE-P6.md` cần đổi

Bản thiết kế **không** được sửa bởi nhánh này — đây là danh sách cho lead. Mỗi dòng: câu đang có (trích nguyên văn), nên thành
gì, bằng chứng. Ba loại: **(Đ)** kết quả khác điều mong đợi — phải đổi trước khi luồng nào dựa vào; **(B)** bổ sung điều bản
thiết kế chưa biết — cần một quyết định; **(S)** chỉ thay nhãn "[PHÉP THỬ Sn]" bằng số đo.

| # | Loại | Ở đâu, câu đang có | Nên thành | Bằng chứng |
|---|---|---|---|---|
| C1 | **Đ** | §2.1 F14: "…nút BẮT ĐẦU của chủ bàn chỉ được xét khi nhận `cmd 5` của người khác, khi `203` gọi tên mình, khi có ghế bị gỡ. **Mỗi `203` ẩn nút SẴN SÀNG của mọi người không phải chủ bàn.**" | thêm: "`203` gọi tên người khác và `202` **không bao giờ tắt** nút BẮT ĐẦU: một chủ bàn cũ còn ngồi vẫn thấy BẮT ĐẦU (đè lên SẴN SÀNG) cho tới một `200 t=2` bất kỳ, một `[1,true]` hoặc một lần chia." | S1-f, hai bộ mã; TLFS:614-626, 1460-1477 |
| C2 | **Đ** | §5.10 bảng vắng mặt: "Chủ bàn không bấm bắt đầu trong 15 s kể từ khi có người sẵn sàng … \| quyền chủ bàn sang ghế có mặt kế tiếp; chủ bàn cũ thành ghế thường, chưa sẵn sàng"; và cuối đoạn "Luật phát lại": "[Cả chuỗi `203 → 202 → các cmd 5`, ở cả hai trường hợp: **PHÉP THỬ S1**.]" | chuỗi đúng cho ghế vừa gắn lại và ghế vẫn gắn nguyên (bỏ nhãn phép thử). Với **chủ bàn cũ còn ngồi** phải chọn một: (a) sau chuỗi, gửi riêng cho nó một `200 t=2` mang uid không ngồi ở bàn — đã thử: tắt đúng nút đó, không đổi gì khác; (b) vá client (gọi `checkBeginButtonState()` ở nhánh `203` / `202`) — người chơi thấy khác nên vào danh sách vá §6; (c) chấp nhận: nút thừa bấm ra hộp "Có người chơi chưa sẵn sàng…", đồng ý thì thành một `cmd 5` "sẵn sàng". Dù chọn gì, câu này phải nói trang của chủ bàn cũ hiện gì | S1-f (ảnh `10-f-old-owner.png` của lượt chạy: G có vương miện, tôi thấy BẮT ĐẦU) |
| C3 | S | §5.3: "Lượt đầu sau `250`: cộng 2.500 ms cho hoạt ảnh chia [PHÉP THỬ S2]." | "…cộng 2.500 ms cho hoạt ảnh chia (S2: thanh lượt đầu chạy 1,94–1,97 s sau khi `250` được gửi; 2,00–2,08 s khi trang chỉ còn 16–26 khung hình/giây ⇒ còn dư ≥ 0,4 s)." | S2 |
| C4 | S + **B** | §5.11: "Khe đó là một lần mờ 0,25 s trên cảnh đã nạp sẵn (TVC:375-383, 395-397 [KIỂM v2]), nên quãng im lặng lấy theo số đo của S2 (dự kiến dưới 1 s)." | "…(S2: khung gửi trong 0,27–0,31 s đầu sau `202` bị bỏ; 0,37–0,39 s khi trang chỉ còn 16 khung hình/giây — khe là lần mờ 0,25 s của client cộng vài khung hình; bàn vẽ xong sau 0,33–0,40 s, 0,46 s khi chậm). Quãng im lặng: ‹lead chốt; số đo cho phép 500–1.000 ms›. **Khung `[4]` gỡ ghế cũng đứng sau quãng im lặng**: tới trong khe đó, nó ném client ra sảnh chính (S8-b2)." | S2; S8-b2 |
| C5 | **B** | §5.10 "Ai được chia": "ping 5 s của chính client (F36) có thể dùng làm dấu hiệu sống — "ghế chỉ được chia nếu socket của nó có khung tới trong 12 s gần nhất" — nhịp ping khi tab hiện / ẩn đo ở S2 rồi lead chốt." | "…"ghế chỉ được chia nếu socket của nó có **ping (khung loại 7)** tới trong 12 s gần nhất" — **không phải khung bất kỳ**. S2: tab hiện ping cách nhau 5,02–5,05 s (12 s = hai nhịp + 2 s); tab ẩn không ping lần nào; nhưng tab ẩn bật "Tự Động Sẵn Sàng" vẫn trả lời mỗi `202` bằng một `cmd 5` — đếm khung bất kỳ thì chính lúc sắp chia một tab ẩn lại thành "còn sống"." | S2 (0 khung trong 22 s ẩn; `cmd 5` sau `202` lúc ẩn) |
| C6 | **B** | §5.10 "Ai được chia": "…ghế đó nhận `202 gS:3` (không `re`) — client vào `VIEWING`: thấy đồng hồ, chữ "Bỏ", kết quả; không thấy lá nào (TS §6.3) [PHÉP THỬ S3]." và §5.10 "Sẵn sàng thuộc về socket đang gắn. `cmd 5` từ ghế không phải chủ bàn, lúc `Waiting`: đặt cờ…" | bỏ nhãn; thêm: "Nút SẴN SÀNG của ghế ngồi xem **vẫn hiện suốt ván** (trừ khi nó ngồi xuống giữa ván) và bấm là gửi `cmd 5` ⇒ `cmd 5` lúc `Playing` từ ghế không được chia: ‹lead chốt — nhận làm cờ cho ván sau và dội lại (biểu tượng bật, nút ẩn), hoặc bỏ (nút đứng nguyên, người chơi bấm không thấy gì)›." | S3 ca 1a |
| C7 | S + **B** | §5.10 "Pha kết quả": "**mỗi ghế vừa ngồi xem nhận một `202` chờ mới + phát lại `cmd 5`** (sau ăn trắng, client đang xem không tự hiện lại nút SẴN SÀNG — [PHÉP THỬ S3])"; §5.10 "Ngồi": "client tự che tới lúc chia (ẩn danh hình thức, đã chốt)" | lý do viết lại: "(sau ăn trắng client đang xem **không hiện gì** của ván đó — không số tiền, không băng-rôn — và tiền ở ghế chỉ đổi khi `202` này tới; nút SẴN SÀNG thì chưa từng tắt — S3)". Ván ăn trắng: gửi hay không gửi `202 gS:3` cho ghế ngồi xem trước `252` thì trang cũng không hiện gì (khác nhau duy nhất: có gửi thì các ghế lộ danh tính). "Ngồi": "…che tới lần chia đầu tiên ghế đó chứng kiến; từ đó ghế nào còn ngồi thì **không được che lại** (S3)." | S3 ca 1d, 3, 4 |
| C8 | S | §2.1 F33; §4.4 "…⇒ client về danh sách bàn và hiện câu đó (F33; **PHÉP THỬ S8**)"; §5.10 "…[PHÉP THỬ S4, S8, S9]" | bỏ nhãn; F33 thêm số đo: "toast bật 0,52–0,57 s sau khi danh sách bàn hiện; trên màn hình 2,45–2,53 s; đọc được 2,07–2,13 s (S4, S8), sau ván thường, sau ăn trắng và giữa ván." | S4, S8-a |
| C9 | S | §4.4: "(Phương án "bàn tự theo sang màu mới" dựa trên F9, cần S5 — làm sau.)" | "(…S5 đạt: `cmd 100` có `lr` trỏ slot kia, gửi giữa bàn, làm client tự đóng socket, mở đường slot kia, đăng nhập và JoinRoom — hai lần; bàn hiện lại lúc chờ và giữa ván. Làm sau.)" | S5 |
| C10 | S | §5.8: "Giá phải nói: người chơi chờ khoảng **10–13 s** (nhịp thử lại 10 s của client) thay vì ~4 s của một lần `kill` ở P4. Một biến thể — giữ `LogIn` chờ … để người chơi về sớm hơn ~5 s — do S7 đo rồi lead chốt"; §7 dòng đầu: "chờ ~10–13 s" | "…client được trả lời sau **10,6–12,5 s** (thử nhanh 0,55–2,5 s sau khi rớt, lần kế đúng 10,0 s sau đó) và người chơi thấy danh sách bàn **1,2–2,4 s sau nữa** (client đổi cảnh; có lượt 4 s): 12,5–13,3 s khi khôi phục mất 8 s (S7); thông báo bật ~0,4–0,5 s sau. Biến thể giữ `LogIn`: được trả lời đúng lúc khôi phục xong (8,00–8,01 s) và về danh sách bàn sau 9,4–10,4 s — sớm hơn 2–4 s; mức lợi = (thử nhanh + 10 s) − thời gian khôi phục. Client giữ đúng **một** socket suốt lúc chờ và không bỏ cuộc (đã thử 26 s) vì ping của nó được trả lời." | S7 ca 1, 4, 4b |
| C11 | S | §5.9 bảng: "**đóng 1012** ngay lúc mở (với trình duyệt, một `503` trước khi nâng cấp cho cùng kết quả — S7 chọn cái rẻ hơn)" | "…(S7: `503` trước khi nâng cấp cho **cùng nhịp thử lại**; trang đọc mã 1006 thay vì 1012 — client không phân biệt)" | S7 ca 3 |
| C12 | **B** | §5.8 chuỗi "Người chơi đọc được gì sau khi host chết", bước 1; §7 cột "Người chơi thấy" của dòng `kill -9` | thêm điều người chơi **thấy trong lúc chờ**: "bàn trông như đang chơi — đồng hồ lượt chạy, nút bấm được, lệnh bấm bị client bỏ im lặng; không màn che, không câu chữ. Sau `[1,true]`: bàn trắng 1,2–2,4 s, rồi danh sách bàn." (Trang trợ giúp — câu 10 — nên nói điều này.) F32 thêm số đo: `cmd 1` trên đường slot ngay trước khi rời bàn: trên màn hình 1,3–1,5 s, đọc được 0,40–0,98 s, tuỳ thời gian client đổi cảnh | S7 ca 1 và đối chứng |
| C13 | **Đ** (lý do) | §5.10 "Pha kết quả": "gửi **một lần, sau khi gỡ gắn**, để nó không thể tới một client đã về danh sách bàn (F34)" | luật giữ nguyên, lý do viết lại: "…để nó không gặp client **đang ở danh sách bàn** — ở đó nó ném client ra sảnh chính, mất câu chữ (S8-b). Hai chỗ điều đó xảy ra được: (i) trong ~0,3 s sau `202` của một JoinRoom (S8-b2) ⇒ khung `[4]` đi sau quãng im lặng của §5.11; (ii) khi client đang chạy danh sách bàn trên chính socket của slot (sau một lần bị ném ra sảnh). Một khung thứ hai tới ngay sau khung thứ nhất thì **bị client nuốt** (bộ nạp của nó đang bận; S8), không ra sảnh chính." | S8-b, b2, "hai lần" |
| C14 | **B** | §5.8 câu mở: "Lệnh sảnh chạy trên socket sảnh (`serverId 0`), ở **bất kỳ màu nào**; chúng chỉ đọc DB (đệm ngắn) và không chạm actor nào."; §2.1 F34 | thêm: "Lệnh sảnh **cũng tới trên đường của slot** và phải được trả lời y như trên đường sảnh: `310` ở mỗi lần cảnh bàn hiện và một lần nữa khi danh sách bàn hiện lúc rời (trước khi client đóng socket slot); và — sau khi client bị ném ra sảnh từ danh sách bàn (F34) — cả LogOut, LogIn, `300`, `313` lẫn JoinRoom kế tiếp: sảnh của client khi đó chạy trên socket của slot." | S4, S8-a (`6:310` trên `/ws/cardgame-s1`), S8-b |
| C15 | S + **B** | `soat/p6/thay-doi-sau-phan-bien.md` §3: "Socket của slot còn mở khoảng 1 s sau khi bắt đầu rời"; bản thiết kế §9 dòng S8 hỏi "socket của slot còn mở bao lâu sau khi client bắt đầu rời" | "socket của slot còn mở **1,5–2,6 s** sau khung rời bàn (client đóng nó ~0,3 s sau khi danh sách bàn hiện; có lượt 4,3 s — đây là việc của bộ nạp cảnh, không phải một đồng hồ); trong 0,8–1,4 s đầu **bàn còn hiện nguyên** và lệnh người chơi bấm vẫn tới server từ socket vừa bị gỡ gắn (đã thấy `253`). Ghế đã gỡ nên với §5.9 đó là lệnh của một socket không gắn bàn nào ("`rid` khác bàn đang gắn … ⇒ bỏ, đếm") — nên nói rõ ở §5.9 rằng luật 1012 của "Hai tab" **không** áp cho ca này: một 1012 ở đây làm client nối lại giữa lúc nó đang đổi cảnh." | S8-a/c, S4, S7 |
| C16 | **Đ** | §2.1 F38: "**Mọi `202` huỷ đồng hồ đó** (`prepareNewGame` dừng mọi tween của node), **mọi `[1,true]` xoá cờ** (`initUI`)"; §5.10: "việc rời đó bị **mọi `202`** và mọi lần nối lại huỷ (F38)" | "mọi `202` **dừng** đồng hồ đó nhưng cờ `forceKick` còn nguyên ⇒ việc rời **nổ ở cuối ván kế** (S9-b); chỉ `[1,true]` mới xoá cờ — nối lại thì huỷ hẳn (S9-b2). Rời theo cờ này, client **không gửi LeaveRoom**: server không được báo." Kết luận "không dùng `reason 3`" không đổi | S9-a, b, b2 |
| C17 | **B** | §5.9 "Hai tab": "**một lệnh phòng tới từ socket không gắn của chính người đang có ghế ở bàn đó ⇒ đóng socket đó (1012)**"; §5.12 dòng 4 | S9-c: sau một lần nối lại trong pha kết quả, đồng hồ kết ván cũ của client gửi trên socket mới, **trước `202`**: `cmd 5` (bật "Tự Động Sẵn Sàng", hoặc người chơi bấm nút SẴN SÀNG hiện trên bàn trắng) hoặc `[4]` (đã bấm rời-khi-hết-ván). `[4]` đã có ở dòng 4 của §5.12. Với `cmd 5`: luật 1012 sẽ đóng đúng socket vừa nối lại, đang chờ JoinRoom của chính nó ⇒ thêm một vòng nối lại vô ích. Đề nghị thêm ngoại lệ: "…trừ khi JoinRoom của chính socket đó cho ghế đó đang chờ trong làn — khi ấy bỏ lệnh." ‹lead chốt› | S9-c0…c3 |
| C18 | **B** | §5.9 "Hai tab": "…Chỉ xảy ra khi người chơi tự bấm, nên không có vòng giành qua lại. [PHÉP THỬ S10]"; §7: "Người chơi mở tab thứ hai khi đang ngồi \| Tab mới giành ghế; tab cũ thôi nhận khung; bấm gì ở tab cũ thì socket của nó bị đóng và nó giành lại ghế" | bỏ nhãn (S10 đạt: ba quãng 12 s không JoinRoom thừa). Thêm: "Luật 1012 là chuyện của **hai cửa sổ cùng hiện**. Khi người chơi **đổi tab** trong một cửa sổ, tab được quay lại tự hành động trước mọi cú bấm: theo mắt nó bàn đang chờ ⇒ nó gửi `[4]` từ socket không gắn (dòng 3 bảng §5.12 trả `[4,true,0,0,0,""]`; nó về danh sách bàn; bấm ô thì `313` dẫn nó về đúng ghế) — **kể cả khi ghế đang giữa ván** mà tab đó chưa thấy ván; theo mắt nó đang chơi ⇒ nó tự đóng socket, nối lại, giành ghế. Cú bấm làm socket bị đóng 1012 thì **mất** (người chơi phải bấm lại)." | S10 ca 1–4 |

Ngoài 18 câu trên: bảng S1–S10 của §9 nên trỏ về tệp này — cột "Trượt thì" của nó chỉ còn dùng tới ở dòng S1 ("chỉnh luật phát
lại": cho chủ bàn cũ còn ngồi, C2) — và dòng "Độ dài quãng im lặng sau ảnh chụp; lề của lượt đầu sau `250` | lead | S2" của
§12 giờ có số đo để chốt (C3, C4).

Không câu nào của §5.14 (bảng lệnh) bị kết quả nào bác: mọi khung server giả gửi theo bảng đó đều được client nhận đúng ở cả
hai bộ mã, kể cả số bể ≥ 2.000.000.000 trong `ri.rid` / JoinRoom và số âm trong `252.mX`.

---

## 7. Client còn làm gì mà bản thiết kế chưa biết

Thấy trên đường đi; cái nào đã thành một câu ở mục 6 thì ghi số câu.

1. **Chủ bàn cũ còn ngồi vẫn thấy nút BẮT ĐẦU** (đè lên SẴN SÀNG) sau khi quyền chủ bàn bị chuyển — C1, C2.
2. **Không khung nào tắt được biểu tượng sẵn sàng của MỘT ghế.** Biểu tượng chỉ tắt khi có `202` (xoá hết), `203` (của chủ bàn
   mới), lần chia, hoặc ghế trống (TLFS:614-633, 1488-1495; S1 đối chứng 2 cho thấy sau `202` không phát lại thì không biểu tượng
   nào còn). Hệ quả cho §5.10 "gỡ gắn là mất cờ": ghế vừa rớt socket **vẫn hiện "sẵn sàng" trên màn hình người khác** và nút BẮT
   ĐẦU của chủ bàn vẫn hiện, cho tới `202` kế — chủ bàn bấm thì nhận câu g của phụ lục câu chữ ở §12 ("Chưa có người chơi nào sẵn sàng.").
   *(đọc mã + S1; chưa có ca chạy riêng)*
3. **Danh sách bàn luôn quay về "Bàn Solo".** Mỗi lần cảnh danh sách bàn được nạp lại (rời bàn, bị gỡ ghế), tab "Bàn 4/4" bị bỏ
   chọn dù người chơi vừa ở bàn 4 ghế. Thấy ở mọi lần ngồi lại bàn 4 ghế của S1, S3, S10 (phép thử phải chạm lại tab mỗi lần).
   Cơ chế — *đọc mã, không có ca chạy riêng*: cuối `onLoad`, TLV gán `tog_solo_mode.isChecked = IsTableSoloMode` (đang `false`)
   trước `tog_4_mode` (TLV:231-232); nhóm toggle không cho tắt toggle duy nhất đang bật nên bật lại nó và bắn sự kiện, và
   handler của nó ghi `IsTableSoloMode = true` (TLV:183-189). Người chơi thấy; nếu muốn sửa thì là một dòng trong danh sách vá §6.
4. **`310` đi trên socket của slot** hai lần mỗi lượt ngồi bàn: lúc cảnh bàn hiện, và lúc cảnh danh sách bàn hiện khi rời
   (ngay trước khi client đóng socket slot) — C14.
5. **Người ngồi xem bấm được SẴN SÀNG giữa ván** — C6. **Ghế đã lộ danh tính không ẩn danh lại** — C7. **Người xem một ván ăn
   trắng không thấy gì** — C7.
6. **Chữ ở ghế sống rất ngắn:** "Cóng" 0,75–0,80 s (do chính `finishThisGame` hẹn tắt nó); "Bỏ" với người ngồi xem 0,74–0,79 s.
   Hành vi gốc của client, không do server.
7. **Trong ván ăn trắng client ở WAITING suốt** (S4): nút rời gửi LeaveRoom ngay, quay lại tab là tự rời — server đang ở pha
   kết quả nên `MayLeave` cho phép; không cần đổi gì, chỉ cần biết.
8. **Host chết: bàn trông như còn sống** suốt lúc chờ, lệnh bấm bị bỏ im lặng; rồi bàn trắng 1,2–2,4 s — C12.
9. **Sau khung gỡ ghế, bàn còn hiện 0,8–1,4 s và lệnh vẫn được gửi** trên socket slot — C15.
10. **Rời theo `reason 3` không gửi LeaveRoom**; `202` chỉ hoãn nó một ván — C16.
11. **Tab ẩn không ping**; tab ẩn bật Tự Động Sẵn Sàng vẫn trả lời `202` bằng `cmd 5` — C5. **Tab hiện lại tự hành động**
    (đang chờ: LeaveRoom; đang chơi: nối lại) — C18.
12. **Số lần JoinRoom:** một lần sau nối lại tại chỗ; một lần sau tải lại trang; **hai lần** sau khi đổi máy chủ vì `cmd 100` có
    `lr` tới giữa bàn (S5). §5.9 đã yêu cầu "JoinRoom lặp lại ⇒ trả lời và ảnh chụp lần nữa" — đúng là cần.
13. **Thời gian client đổi cảnh bàn → danh sách bàn không ổn định:** 0,8–1,4 s từ lúc quyết định rời tới lúc màn hình bắt đầu
    mờ, 1,2–2,4 s tới lúc danh sách bàn hiện — và 3,1–4,0 s ở hai lượt dựng — cùng máy, không mạng. Client nạp lại bundle của
    cảnh mỗi lần đổi cảnh: với luật cache của production (tệp có băm trong tên được giữ một năm) các lần sau lấy từ cache của
    trình duyệt, không ra mạng; lượt chạy đủ thứ nhất, khi server giả còn phát mọi tệp `no-cache`, mỗi lần đổi cảnh là hàng chục
    yêu cầu HTTP — và thời gian đổi cảnh **không khác** (S4: 1,2–1,6 s ở cả hai cách). Mọi con số "người chơi chờ" ở S4, S7,
    S8 đều gồm khoảng này; trên điện thoại nó chỉ dài hơn.
14. **Đăng nhập socket game bài thường kéo theo một lần đăng nhập socket minigame** (và `1005`, `10001` trên đó): cả bộ 18 lượt
    có 242 LogIn game bài (102 trên đường sảnh, 140 trên đường slot) và 186 LogIn minigame. Một lượt ngồi bàn rồi rời = 2 LogIn
    game bài (slot, rồi sảnh) + 1–2 LogIn minigame. Đầu vào cho phép tính tải của §5.18.
15. **Console và lỗi:** không lỗi nào của client trong mọi lượt chạy (0 lỗi không bắt, 0 lỗi bị engine nuốt — mỗi lượt kiểm điều
    này). Hai loại dòng `console.error` duy nhất là đúng chỗ: `kushi no server found!: 1 7` (đối chứng S5) và lỗi bắt tay 503
    của trình duyệt (S7).
16. **Khung client gửi trên socket game bài** qua mọi lượt chạy chỉ gồm những loại đã biết: `[1]`, `[2]` (chỉ sau khi bị ném ra
    sảnh, trên đường slot), `[3]`, `[4]`, `[5]` với `cmd` 5 / 253 / 254, `[6]` với `cmd` 300 / 310 / 313, `[7]`. Không khung lạ.
17. **Không có gì bị HIỆN mà không được hiện.** Server giả không bao giờ gửi cho một ghế lá nó không được thấy (tay bài chỉ ở
    `250.cs` và ở dòng của chính người nhận trong `202 re:1`; ghế khác chỉ là con số tới `252`), và client không vẽ lá nào
    ngoài những lá đó. Thứ duy nhất lộ sớm hơn người ta tưởng là **danh tính** ở bàn "ẩn danh" (mục 5) — đã chốt là hình thức.

---

## 8. Giới hạn của các phép thử, và cách chạy lại

**Không chạy được / không thuộc phạm vi:**
- **S6** — hỏi Caddy trên staging (đường theo slot, `lb_policy first`), không hỏi client: không chạy ở đây.
- **Tab ẩn thật.** Chromium do Playwright lái không bao giờ ẩn trang; "ẩn" ở S2 và S10 là sự kiện `visibilitychange` do phép
  thử bắn (mục S2). Listener của engine chạy thật; việc trình duyệt bóp timer của tab ẩn thì không có.
- **Máy chậm và mạng thật.** Server giả và trình duyệt cùng máy: mọi con số là **sàn**. Phần là đồng hồ của client (ping 5 s,
  thử lại 0,5–2,5 s rồi 10 s, toast 2,5 s, `tfeg`) không đổi theo máy; khe 0,25 s và hoạt ảnh chia giãn nhẹ theo nhịp khung
  hình (đã đo ở 25 và 16 khung hình/giây — mục S2). Phần là việc phải làm (dựng cảnh, đổi cảnh khi rời bàn: 1,2–2,4 s ở đây,
  có lượt 4 s) sẽ dài hơn trên điện thoại và trên mạng.
- **Chỉ Chromium.** Không có Safari / WebView của iOS — nơi chuyện ẩn / hiện tab hay khác nhất.
- **Một client thật.** Các ghế khác do phép thử đóng (trừ S10: hai tab của cùng một người). Hai người thật ở một bàn là việc
  của P6.L.

**Chỗ giao thức để ngỏ, server giả đã chọn** (client không đọc, hoặc đọc mà không phân biệt): `[3,true,0,rid,""]` và
`[4,ok,0,0,reason,msg]` với các chỉ số không đọc bằng 0; `ri` chỉ có `rid, sid, gid, b, Mu`; số bể = 2.000.000.000 + chỉ số
mức cược × 10 + số ghế; `rmT` = phần còn lại của 20 s; `pS` 3 / 2 / 1 / 0 như §5.11; `202` sau `203` gửi cho mọi ghế; ảnh đại
diện là một trong 20 ảnh của bundle `base`; thắng thua tính lá còn lại × mức cược, không phế (client không có ô nào cho phế).
Tệp tĩnh được phát theo đúng luật cache của Caddy (`deploy/caddy/Caddyfile` `@hashed`) từ lượt chạy đủ thứ hai; lượt thứ nhất
phát mọi tệp `no-cache` — không phép kiểm nào đổi kết quả giữa hai cách.

**Chạy lại** (máy viết code; cần bản build client và Chromium của Playwright):

```
(cd e2e && npm ci)                                 # Playwright 1.63.0 (đã ghim); trình duyệt: npx playwright install chromium
node e2e/probes/run.mjs                            # cả mười phép thử, hai bộ mã — khoảng 32 phút (S11: ~45 s một bộ mã)
node e2e/probes/run.mjs S7 S8 --codec msgpack      # vài phép thử, một bộ mã
node e2e/probes/run.mjs S1 --verbose               # in từng bước
node e2e/probes/run.mjs --mutation toast-1s        # tự kiểm: client bị đổi một hành vi từ bên ngoài ⇒ phải ra CHANGED
```

- Mỗi (phép thử, bộ mã) một dòng: `AS RECORDED` · `CHANGED` (kèm hành vi đầu tiên không còn đúng) · `COULD NOT RUN`. Mã thoát 0
  chỉ khi mọi dòng là `AS RECORDED`.
- `CLIENT_BUILD=<thư mục>` để thử một bản build khác (mặc định `C:/SourceCode/Client/build/web-mobile`);
  `E2E_ARTIFACTS_DIR=<thư mục>` để chọn nơi để hiện vật (mặc định trong thư mục tạm của hệ thống).
- Các phép thử chạy lần lượt (không song song): chúng đo đồng hồ của chính client, một trình duyệt thứ hai trên cùng CPU sẽ làm
  lệch số đo.
- **Khoảng cho phép** của các phép kiểm có thời gian không chặt hơn đồng hồ của client: khe 250–1.500 ms (client: mờ 0,25 s);
  chia 1.500–2.600 ms (client: 0,2 + 0,08·12 s rồi bay); ping 4.900–5.600 ms (client: 5 s); thử nhanh 450–2.900 ms (client:
  0,5–2,5 s); thử lại 9.500–11.000 ms (client: 5 + 5 s); toast đọc được 1.900–2.600 ms (client: 0,2 + 2 + 0,3 s); rời theo
  `reason 3` 5.000–5.600 ms sau `252` (client: `tfeg`). Thời gian đổi cảnh khi rời bàn (bộ nạp của client) chỉ bị chặn rất
  lỏng (≤ 8–9 s; host chết với khôi phục 8 s: về danh sách bàn trong 10–16 s).
- **Tự kiểm của chính các phép thử** (CLAUDE.md §4): ngoài đối chứng dựng sẵn trong từng phép thử, bốn đột biến của *client* cài
  từ bên ngoài phải làm phép thử tương ứng báo `CHANGED` và thoát 1 — đã chạy với mã cuối: `ready-button-lost` ⇒ S1 (nút SẴN
  SÀNG không hiện), `ping-every-8s` ⇒ S2 (hai ping cách nhau 8.023 và 8.018 ms), `toast-1s` ⇒ S4 (câu chữ chỉ đọc được 1.103 ms),
  `start-stays-up` ⇒ S11 (BẮT ĐẦU không tự ẩn khi bị chạm: 6 trên 15 hành vi không còn đúng, cái đầu tiên là "chạm ⇒ nút tự ẩn
  trước khi server trả lời").
- Một bản client mới làm đổi một hành vi đã ghi nhận ⇒ dòng `CHANGED`: đọc lại mục tương ứng của tệp này và của bản thiết kế
  trước khi sửa phép thử.
