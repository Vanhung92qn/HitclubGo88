# Thiết kế bot chung — danh mục kiểu bot theo loại game

> **Trạng thái: v3 (2026-10-16) — chủ dự án ĐẢO HƯỚNG: bot ví (kind 2) CHỈ cho game bài; game có ghế và Tài Xỉu TOÀN ẢO.**
> Chờ soát: server-17 (lớp tên ảo, Tài Xỉu), server-69 (Bầu Cua), server-58 (Xóc Đĩa), lead server-b6 (tiền, sổ cái).
> - Chủ bút: phiên Sicbo (server-a2).
> - Tài liệu này thay mọi quyết định bot rải rác trước đó. Game nào làm khác nó là việc phải sửa (§5).
> - v2 (bot ví ngồi ghế, nhóm bot ví, cửa sổ ngồi bàn, dàn ví) bị THAY ngày 16/10 — lý do ở §0 và §2.4. Đừng dựng lại.

## 0. Vì sao có tài liệu này

Chủ dự án, 2026-10-16:

- "thiết kế sao mà hợp lý nhất nhẹ, mà không bị lộ … thống nhất thiết kế bot sao cho phù hợp nhất giờ về sau … chốt để sau này đỡ hỏi
  đi hỏi lại".
- "khảo sát ra rồi đưa danh mục kiểu bot theo loại game, game nào sai thì sửa, còn trong tương lai thì luôn rõ không phải điều tra
  lại".
- Đảo hướng, sau số đo Tài Xỉu ở §1.5:
  - "ban đầu tôi suy nghĩ là bot có ví để giống người chơi thật … nhưng trong quá trình làm nhận ra kiến thức mới bot không ví nó cũng
    không lộ … thì sử dụng bot có ví làm gì cho nặng";
  - "mình cho bot ảo lên bảng xếp hạng thôi, có người thật nếu cao hơn bot ảo thì người thật đứng bảng xếp hạng";
  - "Game bài (Tiến Lên, Phỏm, Poker) bắt buộc cần bot ví: ĐÚNG, nên tôi nghĩ bot ví chỉ sài ở đây thôi";
  - cân cửa: "Bơm vừa thôi chứ bơm mà mạnh quá thì lộ liễu quá";
  - "mình có thể thiết kế theo ý mình phù hợp hiện đại, có thể chuẩn hơn cả sunwin".

**Cách dùng.**
1. Làm game mới ⇒ xếp nó vào MỘT loại ở §3.
2. Dùng đúng mẫu bot của loại đó.
3. Muốn lệch mẫu ⇒ chủ dự án duyệt, rồi ghi vào đây.
4. Số đo bàn live của game gốc (Sunwin…) là ĐIỂM XUẤT PHÁT, không phải khuôn: được làm khác nếu hợp lý hơn, hiện đại hơn. Ví dụ đã
   chốt: tiền ghế 20–200 tr, giàu hơn ghế Sunwin (trung vị Sicbo ~27 tr, Bầu Cua ~6,4 tr).

**Câu hỏi đầu tiên để xếp loại:** nhà cái có ÔM CỬA không (người chơi đấu nhà cái), hay người đấu người có cân cửa và phế?
- Ôm cửa, có ghế ⇒ loại 1 (toàn ảo).
- Cân cửa ⇒ loại 2 (tên ảo trên tiền quỹ thật).
- Có hũ ⇒ thêm §3.3.
- Game bài ⇒ loại 4 (bot ví).

## 1. Luật không đổi cho mọi game

1. **Kết quả mặc định và can thiệp qua Admin:**
   - Mặc định các ván chạy theo RNG mật mã.
   - Các tính năng can thiệp kết quả, lái cầu, steer-by-fund, auto-lose và kích nổ hũ được điều khiển tập trung qua trang quản trị **P8** (hoàn toàn hợp lệ theo `CLAUDE.md §Bối cảnh dự án`). Bot không tự ý can thiệp ngoài kịch bản P8 quy định.
2. **Thông báo sảnh và mọi bảng xếp hạng chỉ có sự kiện thật trong sổ.**
   - Sự kiện thật = thắng theo đúng luật game, quyết toán trong sổ: của người thật, hoặc của một tên kind 3 trên tiền QUỸ thật (Tài
     Xỉu) — theo "Điều kiện sự kiện thật" ở §3.2.
   - Số tiền bịa chỉ hiện trên bề mặt chủ dự án đã duyệt, mỗi bề mặt một công tắc riêng (Vinh danh ảo, §2.3), và CHỈ ở game không cho
     xem lệnh của người khác theo tên.
   - Số tiền bịa không bao giờ vào thông báo sảnh, chat hệ thống, xếp hạng game khác, lịch sử, VIP, thống kê, báo cáo, hay bất cứ
     thứ gì được lưu.
   - 🔴 Bảng xếp hạng nào có THƯỞNG (quà top ngày, sự kiện): tên kind 3 không bao giờ nhận; thưởng về người thật giỏi nhất. Chủ dự án
     quyết khi có thưởng. Bảng chỉ để xem (Vinh danh) thì như chủ muốn.
   - Kind 3 không bao giờ vào VIP, turnover, hoàn trả.
3. **Tiền thật và hiển thị ảo không trộn.**
   - Game có ghế: khách hoàn toàn ảo — 0 dòng DB/sổ cái (e2e mỗi game kiểm "0 dòng cho khách").
     - 🔸 **Ngoại lệ có chủ đích — Xì Hoàng Gia (422)**, chủ dự án duyệt Q23 ngày 2026-11-07 (THIET-KE-XI-HOANG-GIA §19):
       - khách cầm **bài thật** của bộ bài ván, nên tay và nước của khách là dòng DB (`xidach_hand`, `xidach_move`), kèm ghế khách và cược hiển thị (`xidach_guest`, `xidach_guest_bet`);
       - vế **"0 sổ cái" giữ nguyên tuyệt đối**: kind 3 không có tài khoản, vị thế, dòng cược (trigger V264 + đối soát `XiDachGuestsStakeNothing`).
   - Tài Xỉu: tiền "bot" duy nhất là 2 QUỸ mỗi game (tiền nhà, nạp từ `coin_issuance`), cược qua writer như người chơi; mỗi nhịp quỹ
     ghi phần chia theo tên TRƯỚC khi cược (V019).
   - Bot ví (kind 2) chỉ cược tiền thật ở game bài (loại 4).
   - 🔴 Doanh thu thật = phế của người chơi kind 1 không phải tài khoản thử. Số dư `house_rake` KHÔNG phải doanh thu: phần lớn là phế
     quỹ tự khớp (kind 3) và phế bot ví (kind 2), tiền nhà đi một vòng. Mọi bảng hay báo cáo doanh thu loại kind 2, kind 3 và tài khoản
     thử (THIET-KE-P7C §8.5, Q1; lead 2026-10-16; cách tính: VAN-HANH "Doanh thu thật").
4. **"Không lộ" là chuyện hành vi, không phải chuyện kết quả:**
   - xoay vòng có trật tự;
   - tên tin được;
   - một tên chỉ ở MỘT nơi tại một lúc (§2.1);
   - ghế đổi như bàn live của game gốc nếu có số đo (Sicbo 1,76/ván, Bầu Cua 0,62/ván), không có thì 1–2 lượt/ván;
   - ở ghế, người với bot như nhau — ai nhiều tiền thì ngồi (2026-10-14);
   - tiền ghế trong dải ghế của game/phòng (§6);
   - không ai đang đứng hiện giàu hơn người ngồi ghế (Bầu Cua: sau trả có thể lệch tới ván sau, như bàn live);
   - tiền các ghế rải như bàn thật (log-normal), không cụm quanh một số;
   - 🔴 ở game cho xem lệnh theo tên (Tài Xỉu, chi tiết phiên 1007), con số nào trên top hay thông báo cũng phải có lệnh thật đứng sau —
     Vinh danh BỊA ở đó sẽ lộ (server-17).
5. **Nhẹ.** Số đo production, Tài Xỉu 3 ngày tới 16/10 (server-a2, chỉ đọc):

   | | Lệnh | Tiền cược | Bị hoàn |
   |---|---|---|---|
   | Người thật | 41 | 548 tr | 50 tr |
   | Bot mặt (kind 2, ví) | 432.932 | 1.403 tỷ | 23,8 tỷ |
   | Quỹ (kind 3) | 130.358 | 4.324 tỷ | 87,2 tỷ |

   - Bot mặt = 77% số lệnh Tài Xỉu (~100 nghìn/ngày ≈ 1,7/s), toàn tiền nhà đấu quỹ nhà, chọn cửa 50/50 ⇒ không giúp cân cửa. Quỹ
     ~0,5 lệnh/s, một lệnh hiện thành nhiều tên.
   - Tải bot do kế hoạch từng ván quyết, không do số bot "lôi ra" ⇒ bỏ bot mặt là cách DUY NHẤT giảm thật giao dịch bot (server-17).
   - Máy lúc đỉnh 15/10: gamehost 4,4% CPU, Postgres 3,7% CPU, 8 lõi. Game có ghế: 0 dòng ghi.
6. **Triển khai an toàn.**
   - Công tắc bàn ảo của một game và dòng `Crowd__Uses__*` của game đó ship CÙNG một lần, viết thẳng giá trị trong compose (lead).
   - Thông số tiền Tài Xỉu đổi bằng `crowd-settings set` có `--by` + ghi chú dẫn quyết định của chủ; KHÔNG đổi `counter_cap`,
     `counter_step_max` hay tiền tối đa một lượt đại gia cùng lần với thông số khác (lead).

## 2. Vật liệu dùng chung

### 2.1 Tên ảo (kind 3) — vật liệu chính

- **Là gì.**
  - 15.000 tên trên production (đo 16/10), cộng 2 tài khoản quỹ Tài Xỉu (`game.crowd_pool`).
  - Mỗi tên là một dòng `identity.player`: không ví, không login. Riêng quỹ có ví và login.
  - Danh sách tên đưa vào `CrowdNames` = kind 3, không phải tài khoản thử, KHÔNG thuộc `game.crowd_pool` — hai quỹ (7018/7019, tên
    giống người) không bao giờ hiện như một người ở bất cứ đâu.
  - NGƯỜI GỌI phải lọc quỹ: `CrowdNames` là hàm thuần trên danh sách nó được đưa, không đọc DB. Tài Xỉu đã lọc
    (`TaiXiuCrowdStore.ReadIdentitiesAsync`, NOT EXISTS `game.crowd_pool`, ~:106-115); Sicbo, Bầu Cua, Xóc Đĩa phải lọc như vậy hoặc dùng
    lại hàm đó. Tên đại gia thì `CrowdNames` tự loại (theo id).
- **`CrowdNames` (lớp bot, server-17):** hàm thuần — mọi host ra giống hệt, không DB.
  - Một tên chỉ thuộc MỘT (game, công dụng) tại một lúc.
  - API: `CrowdNames.InUse(identities, gameId, kind /* Seats | Guests | Racers */, now, uses, calendar)`, kèm `Free(...)`,
    `Shows(id, …)`, `IsFree(id, …)`, `HeldBy(id, …)`, `Stay(id, …)`. Cấu hình `CrowdUses` là singleton (đăng ký trong `AddTaiXiu`).
  - Công dụng:
    - Seats (ứng viên ghế, game cần — §3.1): KHÔNG nhân độ đầy;
    - Guests (khách bàn): nhân `BotAudience.Fullness(t)` — đường cong mượt, không nhiễu;
    - Racers (người đua Vinh danh ảo): theo ngày nghiệp vụ, mỗi game rút riêng; ghế và khách bù phần tên đi đua (D, dưới);
    - Free (đám đông Tài Xỉu): tên không đua hôm nay và không bị ghế/khách nào giữ lúc ván mở;
    - đại gia ảo Tài Xỉu: tập CỐ ĐỊNH 1% theo hash, LUÔN thuộc Tài Xỉu, bị loại khỏi mọi công dụng khác (ghế, khách, đua, Free). Không
      cho họ đua Vinh danh ảo của game khác — để đơn giản.
  - Tỉ lệ w của mỗi chỗ = Size × 20 ÷ `StayMinutes` ÷ (`Crowd:Reserve` × 0,99); người đua = Size ÷ (Reserve × 0,99). 0,99 vì 1% tên
    đại gia chỉ thuộc Tài Xỉu (p7d). 🔴 `Crowd:Reserve` PHẢI bằng số tên thật (prod 15.000), nếu không mọi cỡ co giãn theo tỉ lệ.
  - **Rút độc lập theo chỗ** (server-17, lead duyệt 2026-10-16; thay các băng nằm liền nhau — đổi cỡ một game từng xáo hết tên mọi game
    gid lớn hơn, server-a2):
    - thứ tự chỗ: gid tăng dần, trong một game ghế trước khách;
    - mỗi tên, mỗi lượt 20 phút, rút một số u RIÊNG cho từng chỗ (`CrowdNames.Draw`, trộn cố định `BotPresence.Mix`: mọi host, cả hai
      màu lúc đổi, ra cùng tên — cấm `HashCode.Combine`, cấm băm chuỗi); tên thuộc chỗ ĐẦU TIÊN có u < ngưỡng;
    - ngưỡng = w ÷ (D − tổng w các chỗ đứng trước), D = phần tên không đua top nào hôm nay = Π(1 − người đua của từng game) ⇒ mỗi chỗ
      giữ ĐÚNG w (băng cũ hụt ~1,1% vì người đua);
    - khách hiện khi u < ngưỡng × độ đầy; tên đã thuộc một chỗ không rơi sang chỗ sau ⇒ trong một lượt tên không đổi game;
    - kiểm lúc khởi động: tổng w ≤ D.
  - Hệ quả: đổi một chỗ KHÔNG đụng tên của mọi chỗ đứng trước nó; chỗ đứng sau chỉ đổi cỡ phần đã đổi (ca thật Xóc Đĩa ứng viên
    ghế 14 → 74: ghế Bầu Cua giữ ~98% tên — băng liền nhau: 0%). 🔴 Game gid NHỎ hơn ra sau (Xóc Đĩa Classic 9, Bầu Cua Classic 12)
    chen lên trước: lúc nó ship, mọi chỗ sau nó đổi ≈ phần của nó, một lần — chấp nhận.
  - Công tắc: không có dòng `Crowd__Uses__*` thì y như hôm nay (đám đông Tài Xỉu rút từ mọi tên). Dòng của mỗi game vào cùng lần ship
    của game đó.
- **Ở cấp NGÀY.** Người đua Vinh danh ảo của các game được trùng nhau: một đại gia lên top nhiều game là chuyện thật (chủ dự án).
- **Phân bổ** (tên giữ chỗ cho một công dụng) = số có mặt lúc đỉnh × 20 phút ÷ thời gian một tên ở (`StayMinutes`) — công thức của
  `CrowdNames` (server-69 tính; server-17 xác nhận):
  - Bầu Cua: ứng viên ghế 14 × 20/14 = 20 + khách 90 × 20/6,4 ≈ 281 ⇒ ~301;
  - Sicbo: ứng viên ghế ~10 × 20/8 = 25 + khách ~90 ở ~5 phút (phiên 5 ván) ≈ 360 ⇒ ~385;
  - Xóc Đĩa (đo, server-58): ứng viên ghế Long 14 × 20/5 = 56 + khách 4 phòng 91 × 20/4 = 455 ⇒ 511;
  - người đua Vinh danh 20/game;
  - Tài Xỉu: đám đông đến 2.500 tên/ván + nhóm đại gia ảo (~150, theo hash).
  - Mỗi game tính lại theo thời gian ở thật của nó. Cộng ba game có ghế ~1.200 — xa 15.000.
- **Tính năng tìm theo tên sau này** (chuyển tiền, hồ sơ, kết bạn…): tên kind 3 không ví, không login ⇒ phải xử lý trước khi mở tính
  năng. Admin gắn nhãn bot/kind để phân biệt (chủ dự án 16/10). Hôm nay chưa có chuyển tiền người→người (chỉ công cụ thử
  `HarnessTransfer`, `E2eTransferCommand`); hồ sơ chỉ xem được của chính mình (`ProfilesPopup`).

### 2.2 Đám đông vô danh và số người xem — 0 DB

- **Chip vô danh bay vào cửa:**
  - Sicbo: chip "a".
  - Xóc Đĩa: chip dưới uid "0", đứng cuối 901, client cho bay từ nút người ẩn.
  - Bầu Cua không có, vì ở đó mọi người được liệt kê.
- **Tiền đám đông mỗi cửa:** Xóc Đĩa.
- **Đường cong giờ `BotAudience`** (đỉnh 407 → 1.000, 14 → 1.000, 16 → 100):
  - Sicbo, Xóc Đĩa: hiện thành số người xem.
  - Bầu Cua: KHÔNG hiện số người xem; đường cong chỉ là ĐỘ ĐẦY bàn (số khách = 100 × độ đầy, ≥ 40).
  - Lô Đề Nhanh (303 → 100, 2026-10-29): không hiện số; đường cong là độ đầy phòng chat (số tên = 60 × độ đầy) và ngày của Vinh danh ảo.

### 2.3 Tiện ích hiển thị (mỗi cái một công tắc)

- **Vinh danh ảo (số bịa).**
  - 20 người đua kind 3 mỗi ngày; tiền là hàm thuần của ngày + giờ; người thật xếp chung theo tiền.
  - Chia tiền chung một lớp `CrowdRace` (17/10, server-2d duyệt; từ 18/12 ở `Platform.Infrastructure/Games/Crowd` để Api dùng cho top ảo MD5): đích cuối ngày + nhịp + độ lệch của MỖI người đua rút từ
    băm (ngày, id) của chính nó, KHÔNG theo chỉ số/hạng trong danh sách ⇒ thêm/bớt một tên chỉ đổi dòng của nó (+ dòng dẫn đầu nếu
    chính nó dẫn). Dẫn đầu = tên băm thấp nhất, đích = L của ngày (đúng dải cũ); tên khác hướng tới L × k^-Decay, k = max(2, (Size+1)
    × băm). Sicbo 407, Bầu Cua 16, Xóc Đĩa 14 (mỗi phòng Size ÷ 4) dùng chung; không dòng `Crowd__Uses__<gid>__Racers` ⇒ không người
    đua (`CrowdComposeTests` bắt compose có dòng đó cho mọi top ảo đang bật).
  - CHỈ ở game KHÔNG cho xem lệnh của người khác theo tên: Sicbo (đỉnh cuối ngày 300 tr–1 tỷ), Bầu Cua (15–40 tr). Người đua không
    bao giờ ngồi bàn của game đó. (Lô Đề từng có — chủ dự án duyệt 2026-10-29 —, nhưng client đời B không có bảng vàng Lô Đề nào:
    `LoDeVirtualTop` và `LoDeClassicVirtualTop` xoá 27/12 cùng dây đời B của 302.)
- **Top từ lệnh thật (không bịa):** Tài Xỉu — người thật + đại gia ảo trên tiền quỹ (§3.2).
- **Chat bot.**
  - Người nói lấy từ tên đang có mặt; mỗi host nói với người của nó; chỉ kể, không ghi DB — trừ chat Tài Xỉu, lưu theo playerId
    (`TaiXiuChatStore.cs:9`), tên kind 3 đăng được.
  - Trần: Sicbo 20 dòng/phút/host, Bầu Cua 15 dòng/giờ, Xóc Đĩa 20 dòng/phút/phòng/host, Lô Đề Nhanh 10 dòng/phút/host.
  - Lô Đề Nhanh (không bàn, không ghế — lệch mẫu loại 1, chủ dự án duyệt 2026-10-29, `THIET-KE-LO-DE.md` §18): người nói là khách
    `Crowd__Uses__303__Guests`; nói cả khi phòng chưa ai (giữ 30 dòng cho người vào); lời gọi số là `BetKind` thật, câu ăn/trượt và câu
    đọc bảng giải tính bằng luật của chính game trên bảng giải thật.

### 2.4 Kho bot ví (kind 2) — CHỈ cho game bài

- **Kho.** 2.000 tài khoản, giữ nguyên, không xoá. Đang giữ 424,8 tỷ tiền chơi (đo 16/10).
  - Để nguyên. Thu về là tuỳ chọn sau này: cùng bút toán `coin_issue` đảo chiều, kèm sửa đẳng thức báo cáo bot: NetBotLoss = Issued −
    Reclaimed − Held (Reclaimed là số dương đã thu về; kiểm: I − R − (H − R) = I − H), hay dạng có dấu NetBotLoss = Issued + ReclaimNet −
    Held với ReclaimNet = phát − thu ≤ 0 (dạng server-17 đang có) — chủ dự án + lead quyết.
- **Tới khi có game bài:** không cược, không bù ví, không ngồi ghế, không chat.
- **Giữ đăng nhập:** `BotLoginKeeper` trên WORKER giữ đăng nhập kind 2 của cả kho, 30 phút một lần, chạy cả khi bot Tài Xỉu tắt — để chạy
  luôn (rẻ; game bài sẽ cần đăng nhập còn sống). Hai QUỸ kind 3 vẫn do `TaiXiuCrowdDirector` giữ (~:271), không phải keeper.
- **Bot mặt Tài Xỉu hiện tại** (5% số tên, cá mập ×100) chạy tới bước 4 của §3.2.
- **Lõi nhóm** (BotGroups, BotPresence v2, BotWealth — server-17) CẤT lại cho game bài; main giữ `Bots__ActiveGames` "100".
- **Đã HUỶ 16/10 — đừng dựng lại:** bot ví ngồi ghế, nhóm bot ví cho game có ghế, cửa sổ ngồi bàn (TableWindow), dàn lại ví
  (respread) cùng hợp đồng của nó, BotSeatWallets, `face_percent`/`whale_times`. Lý do:
  - bàn có ghế cược ảo nên bot ví không thêm gì so với tên ảo;
  - ở Tài Xỉu bot mặt là 77% số lệnh mà không giúp cân cửa;
  - ví bot cụm quanh 100 tr (thường p10–p90 = 97–102 tr) nên muốn ngồi ghế phải dàn ví — một đường tiền mới. Không dùng bot ví thì
    cả việc đó biến mất.

## 3. Danh mục theo loại game

### 3.1 Loại 1 — Bàn có ghế, nhà cái ôm cửa: TOÀN ẢO

**Game:** Sicbo 407, Bầu Cua 16, Xóc Đĩa 14, Rồng Hổ 507, Baccarat Kim Tài 420 (2026-10-29, khuôn Sicbo), Aviator 506 (2026-11-02, không ghế: `THIET-KE-AVIATOR.md` §14). Sau này: Roulette…

| Thành phần | Mẫu chung |
|---|---|
| Tiền thật của bot | KHÔNG. 0 dòng DB/sổ cái từ khách: ví, tổng cửa thật (`sicbo_round_gate`, `baucua_round_gate`), P7b, báo cáo bot, VIP. e2e mỗi game kiểm "0 dòng cho khách". |
| Khách (ghế + đứng) | Tên kind 3 từ `CrowdNames`. Tiền ảo theo dải của game/phòng, log-normal hoặc đều theo log (không cụm), chỉ trong bộ nhớ host; đổi theo cược ảo và trả ảo theo kết quả thật. |
| Nguồn ghế — chọn một | **(a) Một phân phối khách chung**, N người giàu nhất ngồi — chỉ khi phân phối đó tự đặt ghế đúng dải cả lúc đỉnh lẫn lúc vắng: Xóc Đĩa 3 phòng nhỏ (mọi khách trong [1; 20 tr]; lúc vắng ~6 khách < 8 ghế thì mọi khách đều ngồi). **(b) Hai công dụng tên** — "ứng viên ghế" (cỡ = số ghế + dư, KHÔNG co theo độ đầy, tiền log-normal trong dải ghế, phiên dài theo đích đổi ghế) và "khách đứng" (tiền theo phân phối của game, co theo độ đầy, CHẶN DƯỚI ứng viên ghế nghèo nhất đang có mặt): **Bầu Cua** (ứng viên 14, tiền đều theo log trong 20–200 tr, trung vị ~63 tr — bậc thang, ở ~14 phút ⇒ ~0,62 đổi ghế/ván; khách 90 theo phân vị live, 20% = 0, ở ~6,4 phút); **Xóc Đĩa Long** (ứng viên 14, trung vị ~140 tr, σ ~0,2, trong [100; 200 tr] — tiền ngoài dải RÚT LẠI, không kẹp, nên không tổng nào dồn ở biên; ở 5 phút ⇒ đo 1,35 đổi ghế/ván, thiếu < 8 ứng viên 0,3% lúc đỉnh / 2,7% lúc vắng — ở 4 phút thiếu 4,7%, 12 ứng viên thiếu 9%; khách đứng 4 phòng 91 ở 4 phút); **Sicbo** (ứng viên ~10 trong [20; 200 tr], ở ~8 phút ⇒ ~1,76 đổi ghế/ván). Số cụ thể xác nhận bằng mô phỏng trước khi ship. Vì sao không (a): mô phỏng 16/10 — Long ghế thứ 8 < 100 tr ở 94% lúc vắng, 15% lúc đỉnh (server-58); Sicbo (σ 1,3) ghế thứ 7 < 20 tr ở 65% lúc vắng 40 khách, 1% lúc đỉnh (server-a2). |
| Ai ngồi | N người GIÀU NHẤT bàn, người thật hay khách như nhau. Ghế khách chỉ đổi giữa hai ván. **Bầu Cua** — client tự xếp theo vàng, chỉ khi có 202 hoặc START_GAME (không xếp lại khi vàng đổi qua 901/908); server gửi 200 của khách ở đầu ván, trước 904 (`BauCuaController.ts:1150-1199, 1223-1235, 756-771`). **Sicbo** — server xếp 7 ghế (`SicboRoom.Seat`). **Xóc Đĩa** — server chọn 8 người giàu nhất (người thật trên host + khách) vào danh sách của từng phòng; client tự xếp ghế trong 8 người đó (GV:1729-1775). |
| Sàn cược ghế | Cược ảo của khách ngồi ghế không bao giờ kéo tiền nó xuống dưới người đứng giàu nhất — MỌI người đứng: người thật, khách đứng, ứng viên ghế chưa vào top — cả lúc cược lẫn sau trả. Ngoại lệ **Bầu Cua**: khách đứng CÓ cược nên chỉ chặt được lúc cược; sau trả (908) một người đứng thắng lớn có thể vượt một ghế tới START_GAME kế, khi client xếp lại — như bàn live (cấm khách đứng cược thì lệch live, cắt tiền thắng thì lộ trong 908). Sicbo có (`PlanSeats`, `SicboVirtualPlan.cs:162-169`); Xóc Đĩa có (`XocDiaVirtualPlan`, phải truyền người thật đứng); Bầu Cua có (baucua/vt 6a56c10: `BauCuaVirtualTable.Seat`/`BelowTheSeats`, `BauCuaVirtualPlan.SeatMoney`). |
| Khách đứng có cược? | Theo client. **Bầu Cua** liệt kê mọi người ⇒ khách đứng cũng cược ẢO, nhận trả ẢO. **Sicbo, Xóc Đĩa** ⇒ khách đứng không cược riêng (phần tiền đó là đám đông vô danh, §2.2); tiền giữ nguyên lúc đứng. |
| Số khách | Đỉnh ~100 (Xóc Đĩa 105), vắng ≥ 40, theo `BotAudience` của game. |
| Độ đổi ghế | Như bàn live của game gốc nếu có số đo (Sicbo 1,76/ván, Bầu Cua 0,62/ván); không có thì 1–2/ván (Xóc Đĩa). Chỉnh bằng độ dài phiên khách kind 3; đo bằng mô phỏng trước khi ship. |
| Đám đông vô danh | Theo client (§2.2). |
| Vinh danh ảo | Công tắc riêng; người đua ≠ khách bàn. |
| Chat bot | Công tắc riêng. Sicbo, Bầu Cua: khách ngồi lẫn đứng; Xóc Đĩa: chỉ 8 người trong danh sách (chủ dự án 15/10). |
| Hũ | Bot không đụng hũ (§3.3). |

**Tới và rời bàn.**
- Khách tới/rời báo bằng khung danh sách của game ở đầu ván; ghế khách chỉ đổi giữa hai ván.
- Ghế người thật theo game: Sicbo — người thật đang ngồi giữ ghế hết ván; Xóc Đĩa — đổi lúc người thật tới hay đi (giữa ván).

**Hệ quả của "ai nhiều tiền ngồi".** Người thật nghèo hơn khách thì đứng; hai người thật cùng phòng có thể không thấy nhau trên ghế.
Xóc Đĩa Long: khách 5–200 tr, tiền đăng ký lab 10 tr ⇒ người thật gần như luôn đứng (trong 1106).

**Kiểm trước khi ship (mỗi game loại 1):**
1. e2e: 0 dòng DB cho khách.
2. Không ai đứng giàu hơn ghế, cả lúc cược lẫn sau trả (Bầu Cua: lúc cược; sau trả như bàn live, §3.1).
3. Không tên nào hiện hai nơi cùng lúc.
4. Đỉnh/vắng đúng số khách.
5. Đổi ghế đúng đích (mô phỏng).
6. Vinh danh ảo chỉ có trong đúng câu trả lời Vinh danh.
7. Tiền các ghế rải như bàn thật, không cụm.
8. Tiền ghế nằm trong dải ghế cả lúc đỉnh lẫn lúc vắng (mô phỏng); nguồn ghế (a) không đạt thì dùng (b).

### 3.2 Loại 2 — Cân cửa, không ghế: Tài Xỉu 100 — tên ảo trên tiền QUỸ thật (server-17)

**Luật.** Người chơi đấu nhau; nhà cái không ôm cửa.
- Bên nặng được hoàn phần chênh, từ lệnh CUỐI ngược lên.
- Người thắng nhận 2m − phế. Phế = ⌊m × bp / 10.000⌋, prod 200 bp.
- Tổng hoàn + trả + phế = tổng cược, khớp từng xu (`Games.TaiXiu/RoundRules.cs:41-48`).

**Đích (chủ dự án 16/10): không bot ví.** Người cược gồm:
- **Người thật.**
- **Đám đông tiền THẬT gom quỹ (kind 3).**
  - Hai ví quỹ mỗi game, một quỹ cho mỗi cửa.
  - Quỹ đặt từng nhịp qua đường cược thật; mỗi nhịp ghi TRƯỚC khi cược và chia thành lệnh con mang tên kind 3
    (`TaiXiuCrowdStore.cs:59-67, 146-210`). Lệnh con ≤ `share_max` 10 tr.
- **Đại gia ảo — "lượt vào của đại gia" (server-17; chủ dự án duyệt code 16/10).**
  - Tên đại gia: 1% tên kind 3 (~150/15.000), chọn thuần theo hash của id. Tên đại gia KHÔNG BAO GIỜ nằm trong lệnh con thường ⇒ 1007 của
    họ chỉ gồm lượt vào lớn, và top = tổng đúng những gì 1007 hiện.
  - Mỗi ván, mỗi cửa có số lượt vào ~Poisson theo giờ (đỉnh ~3/ván cả hai cửa). Mỗi lượt là MỘT nhịp quỹ riêng, đứng tên MỘT tên đại gia
    đang có mặt (cùng ca 20 phút như đám đông); 50–500 tr, trung bình ~100 tr, số kiểu người thật; thời điểm ngẫu nhiên trong giờ cược,
    không rơi vào vùng im cuối.
  - Đi qua CHÍNH `TaiXiuCrowdStore.WriteChunkAsync` (khoá 'CROW' + trần `counter_cap`) ⇒ lượt vượt trần bị từ chối và bỏ qua (điều
    kiện c); tên ghi cùng nhịp, TRƯỚC lệnh cược, trước xúc xắc (điều kiện a).
  - Không chỉ là nâng `share_max`: nhịp quỹ thường hôm nay chỉ ~35 tr (750 tr/cửa ÷ ~20 nhịp).
  - Tổng mỗi cửa lúc đỉnh: nền đám đông 750 tr + đại gia ~150 tr ⇒ ~0,9–1 tỷ/cửa. Ước tính ~27 lượt/tên/ngày ⇒ top 1 ~1,5–2 tỷ/ngày (ít tên
    đại gia hơn thì top cao hơn).
  - Thay chỗ của cá mập bot mặt: lệnh 50–200 tr trong 1007 hôm nay chỉ đến từ bot mặt.
  - Thông số trong `game.crowd_settings` (luật "mọi nút trong admin"): tỉ lệ tên đại gia, số lượt vào/ván lúc đỉnh, tiền TRUNG BÌNH và
    tiền TỐI ĐA một lượt (tối đa ≤ 500 tr) — migration nhỏ; mặc định 0 lượt = TẮT khi ship.
  - Mỗi cột mới có CHECK với trần trên trong DB và `GRANT UPDATE` theo cột như V019:122 (lead).

**Top ngày và thông báo thắng lớn — từ lệnh thật, không bịa.**
- Top = người thật + đại gia ảo, xếp chung theo tiền (chủ dự án 16/10).
- `TaiXiuRankingStore` cộng lãi ròng của tên đại gia, đọc từ `crowd_chunk` của các ván ĐÃ quyết toán (điều kiện b). Đọc tăng dần theo
  sid như bây giờ — rẻ, chỉ vài nghìn lượt/ngày (lệnh con thường ~3 triệu/ngày không bao giờ được quét). Quỹ và tên thường vẫn bị loại.
- Lãi ròng mỗi lượt dùng ĐÚNG hàm mà 1007 hiển thị (lead): m = tiền nhịp − hoàn của nhịp; thắng = m − phế tính trên m; thua = −m.
  - Test: một tên trong một ngày, top(tên) = Σ các dòng 1007 của nó, khớp từng xu.
  - Phế trong sổ của quỹ tính trên tổng cược của quỹ, nên làm tròn từng nhịp có thể lệch một xu với sổ — được cho hiển thị, miễn top và
    1007 khớp nhau.
- `crowd_chunk` bị P7b xoá sau 30 ngày (V020): top NGÀY đọc chunk được; bảng tuần/tháng/mọi thời gian phải đọc thống kê báo cáo, không
  đọc chunk.
- Thông báo thắng lớn ở sảnh: nền tảng mới CHƯA có tính năng này. Khi làm thì đọc từ lượt vào đại gia đã quyết toán.
- **Điều kiện "sự kiện thật" (lead 16/10):**
  - a. Tên và số tiền mỗi nhịp cố định TRƯỚC xúc xắc (V019:12, "stored ONCE, before the chunk's bet"), kể cả nhịp đại gia. Không bao giờ
    chọn tên SAU kết quả để làm người thắng — đó là bịa sự kiện.
  - b. Mọi con số được xếp hạng hay thông báo đọc từ dòng `crowd_chunk` đã quyết toán + kết quả ván — đúng số 1007 hiện; không tính
    riêng, không làm tròn lên.
  - c. Nhịp lớn là phần chia của lệnh cược thật của quỹ trong sổ; không thêm tiền ngoài sổ; phần cược thêm tính vào độ lệch của quỹ,
    nên `counter_cap` vẫn chặn ván.
  - d. Thưởng theo bảng xếp hạng: kind 3 không bao giờ nhận (§1.2).
  - e. Kind 3 ngoài VIP, turnover, hoàn trả.

**Bơm đối ứng — "bơm vừa"** (`CrowdPlan.cs:83-102`):
- Quỹ chỉ bơm vào cửa NHẸ: `counter_percent`% độ lệch × nhiễu 0,7–1,3, mỗi bước ≤ `counter_step_max`; nhịp ~2,5 s.
- Không bơm trong `counter_quiet_ms` cuối. Ai đổ tiền giây chót thì cân cửa HOÀN phần lệch, quỹ không đỡ.
- Trần thua mỗi ván: quỹ không lệch quá `counter_cap` về một cửa; nhịp vượt trần bị từ chối trong giao dịch ghi (`:181-184`).
- 13/10: 40% + im 3 s ("bơm từ từ"). **16/10: 70% + im 1,5 s** (chủ dự án: "Bơm vừa thôi chứ bơm mà mạnh quá thì lộ liễu quá"; lead
  OK). Trần không đổi: `counter_cap` 5 tỷ, `counter_step_max` 500 tr.
- Phơi nhiễm (server-17):
  - lệnh đặt lúc 5,1 s trước đóng: cũ khớp ~0–52% (đo được 33%), mới ~49–99%;
  - lúc 2 s: cũ hoàn hết phần lệch, mới khớp 0–91%;
  - cá mập 2 tỷ giây chót: khớp ≤ 1 tỷ, còn lại hoàn;
  - với lượng người thật hiện nay, phơi nhiễm thực ≤ ~70 tr/ván, kỳ vọng 0.
- Thông số ở `game.crowd_settings`, có CHECK (V019:57-58), đọc lại mỗi ván. Prod sau 16/10: `peak_bettors` 2.500, `peak_stake` 750 tr,
  `counter_cap` 5 tỷ, `counter_step_max` 500 tr, `counter_percent` 70, `counter_quiet_ms` 1.500, jitter 8%.

**Tiền của ai.**
- Quỹ nạp từ `coin_issuance` (tiền nhà).
- Quỹ đấu quỹ: nhà cái hoà.
- Quỹ đấu người: nhà cái là đối thủ đúng bằng phần khớp, tối đa `counter_cap` mỗi ván, kỳ vọng 0.
- Nhà cái kiếm bằng PHẾ. Báo cáo bot có phần quỹ (`BotReportQuery.cs:118-130`).

**Ai thấy gì.**
- Trong ván: tổng tiền + số người mỗi cửa.
- Sau ván (1007): từng lệnh con và lượt vào đại gia theo tên kind 3, có tiền, giờ, phần hoàn.
- Đối soát: tổng hiển thị = lệnh thật (`LedgerReconciler.Crowd.cs`).
- Top: người thật + đại gia ảo, theo điều kiện trên. VIP: không có kind 3.

**Đi từ hôm nay tới đích** (server-17 làm, lead soát từng bước):
1. Bơm 70% + im 1,5 s qua `crowd-settings`, không deploy. server-17 gửi lead số phơi nhiễm trước/sau và đọc dòng quỹ trong báo cáo bot
   sau một giờ.
2. Ship đại gia ảo + top từ lệnh thật với lượt vào TẮT (mặc định 0), qua CI + lead. server-17 trình chủ dự án kế hoạch kỹ thuật trước
   khi code.
   - Ship này cũng phải ĐẦU một ngày nghiệp vụ (ngay sau 00:00 VN): từ đó `CrowdNames` loại tên đại gia khỏi người đua của mọi game ⇒
     ngày nào trong người đua Sicbo có một tên đại gia (~19%) thì danh sách đổi ngay lúc deploy (server-17). Làm liền với bước 3: deploy
     (lượt vào TẮT) ⇒ chụp báo cáo bot ⇒ bật lượt vào ⇒ probe.
3. Điều kiện trước: người đua Vinh danh ảo của mọi game đã rút qua `CrowdNames` (Racers). ✅ Sicbo XONG — f7e6ecd LIVE 16/10 (câu đọc
   loại quỹ + tài khoản thử; `Crowd__Uses__407__Racers__Size` "20"; 16/10: 21 tên rút cho 407, 0 quỹ, 0 tài khoản thử). Bầu Cua và Xóc
   Đĩa: người đua qua CrowdNames ngay từ lần ship bàn ảo của họ.
   Bật lượt vào ĐẦU một ngày nghiệp vụ (nhịp thường ghi trước bản (2c) có thể đã chứa tên đại gia; bật giữa ngày thì 1007 của tên đó
   trong ngày gồm cả phần chia thường mà top không cộng), khi bot mặt VẪN chạy. Đo bằng KỊCH BẢN, không chờ lưu lượng thật — một giờ thật thường không có lệnh người thật nào
   (41 lệnh/3 ngày) nên không chứng minh gì (lead):
   - tài khoản thử đã đánh dấu (`e2e-mark-test-account`) đặt bộ lệnh cố định, vd. 1/10/70 tr lúc 15 s, 5 s và 2 s trước đóng, vào cửa mà
     quỹ đang nghiêng ngược, vài ván mỗi mốc; ghi phần khớp của từng lệnh;
   - kèm: đối soát sạch; top có đại gia và khớp 1007 (soát tay vài tên); test đơn vị `CrowdPlan` cho luật bơm.
4. 🔴 Tắt bot mặt (literal compose `TaiXiu__Bots__Enabled: "false"`; đám đông nhận 100% số tên), chạy lại ĐÚNG kịch bản bước 3 — điều
   kiện của lead: chỉ riêng quỹ đỡ đủ cửa đối diện của người thật.
   - Đạt = phần khớp không tệ hơn bước 3, trong nhiễu. Mốc hôm nay: người thật bị hoàn 50/548 tr ≈ 9%.
   - Quỹ phải bù phần ~350 tr/ván (hai cửa: 1.403 tỷ ÷ 3 ngày ÷ ~1.329 ván) hiện do bot mặt góp.
   - Dữ liệu thử để lại trong lab được.
   - Chat Tài Xỉu (chủ dự án 16/10: "Tên đám đông chat"): `TaiXiuBotChatter` nói qua tên kind 3 đang có mặt; đại gia ảo khoe nhiều hơn;
     giữ trần 20 dòng/phút.

Mỗi bước: chụp báo cáo bot ngay TRƯỚC và một giờ SAU (lead).

Tới bước 4, bot mặt (5% số tên, cá mập ×100) vẫn chạy như hôm nay. Kho ví 2.000 bot ngủ sau đó.

**Áp cho game cân cửa khác** (người đấu người, có hoàn bên nặng + phế):
- Dùng lại nguyên: `CrowdPlan`/`CrowdSplit`, tên kind 3, đại gia ảo, bảng `crowd_chunk` + đối soát + dọn ở bước nén (mẫu V020), top từ
  lệnh thật.
- Mỗi game thêm: một dòng `crowd_settings`; hai quỹ (`create-crowd-pools <gid>`); hai móc trong kho ván (tổng/số người mỗi cửa, mở
  rộng chi tiết phiên).
- KHÔNG áp cho game nhà cái ôm cửa (Rồng Hổ/Baccarat dạng ghế). Các game đó thuộc loại 1.

### 3.3 Loại 3 — Game có hũ / jackpot (server-17)

**Hiện trạng: nền tảng mới CHƯA có game hũ nào.**
- `jackpot/all` trả rỗng (`ClientConfigEndpoints.cs:91`).
- Tài khoản `JackpotReal` 40 / `JackpotPromo` 41 giữ chỗ, chưa ai dùng.
- Bầu Cua và Xóc Đĩa bản 1: hũ TẮT, lịch sử hũ trả rỗng.

**Quy định về hũ (theo `docs/THIET-KE-HU.md` Mô hình A đã chốt):**
- Áp dụng **Hũ ẢO (Mô hình A)**: Tách rời sổ cái, tích luỹ hiển thị, không tự nổ ngẫu nhiên mà nổ theo lệnh Admin hoặc mẫu trúng do P8 điều khiển.
- Thưởng nổ hũ chia cho bot/khách ảo hiển thị và ghi vào lịch sử hũ riêng (`game.jackpot_history`), không làm lệch sổ cái đối soát.
- Loại 4 (bot ví cược thật): khi có game bài có hũ, chủ dự án chọn:
  - **A — bot như người:** bot góp vào `JackpotReal` cùng tỉ lệ bằng chính bút toán của người chơi, trúng theo CÙNG luật ngẫu nhiên;
    bot trúng là sự kiện thật nên được thông báo; tiền bot trúng là tiền nhà quay về nhà.
  - **B — bot không chạm hũ:** hũ chỉ lớn từ người thật + tiền mồi `JackpotPromo`; mọi lần nổ đều là người thật.

### 3.4 Loại 4 — Game bài (Tiến Lên, Phỏm, Cát Tê, Poker…) — bot ví

- Bot ví có "não" (`BotBrain`), cược tiền thật qua writer của game, như người chơi — nơi DUY NHẤT dùng bot ví (chủ dự án 16/10).
- Dùng kho §2.4. Nhóm, lượt, bù ví thiết kế khi làm (lõi nhóm server-17 đã cất). Hũ: A/B ở §3.3.
- Thiết kế chi tiết (đề xuất 2026-10-28): `docs/THIET-KE-BOT-GAME-BAI.md`. Kho §2.4 không còn trên production sau lần dựng lại DB
  25/10 (0 tài khoản kind 2, kiểm 28/10).

## 4. Số liệu từng game

| | Sicbo 407 | Bầu Cua 16 | Xóc Đĩa 14 | Tài Xỉu 100 |
|---|---|---|---|---|
| Loại | 1 | 1 | 1 (4 phòng: Long 60, 3 phòng nhỏ × 15) | 2 |
| Ván | ~60 s | ~32 s | ~30 s | 50 s cược |
| Ghế | 7 (server xếp) | 8 (client xếp) | 8/phòng; server chọn 8, client xếp | — |
| Khách đỉnh / vắng | 100 / 40 | 100 / 40 | 105 / 42 | đám đông đến 2.500 tên/ván |
| Tên kind 3 giữ chỗ (§2.1) | ~385 (ứng viên 25 + khách ~360) | ~301 (ứng viên 20 + khách ~281) | 511 (ứng viên Long 56 + khách 455) | theo ván + ~150 đại gia |
| Tiền khách | log-normal trung vị 5 tr [300K; 200 tr] | phân vị live (20% = 0, đỉnh 120 tr) | Long trung vị 50 tr [5; 200 tr], nhỏ 4 tr [1; 20 tr] | quỹ: `peak_stake` 750 tr/cửa |
| Tiền ghế (chốt) | 20–200 tr | 20–200 tr (A, đều theo log, trung vị ~63 tr) | Long 100–200 tr; nhỏ 1–20 tr | — |
| Ghế Sunwin (đo) | trung vị ~27 tr (p10 17, p90 40, max 49) | trung vị 6,4 tr (2,6–95,6) | không đo | — |
| Đổi ghế (đích) | 1,76/ván (Sunwin, bản ghi 11/10) | 0,62/ván (Sunwin, bản ghi 15/10) | 1–2/ván | — |
| Vinh danh | thật + ảo (công tắc) | thật + ảo (công tắc) | thật (tổng cược hôm nay theo phòng) | người thật + đại gia ảo (lệnh thật) |
| Chat bot | có (công tắc) | có (công tắc) | có (công tắc; chỉ 8 người trong danh sách) | bot mặt → tên kind 3 (bước 4) |
| Hũ | không | không (bản 1) | không (bản 1) | không |

Xóc Đĩa đời B 2009 (Hitclub, Go88; 18/12): khách chỉ ở bốn phòng nhà cái, lúc đông Long 18 · Hổ 10 · Sư 12 · Phụng 567, mỗi phòng 8 khách
quen; tiền phòng nhỏ như Xóc Đĩa 14 phòng nhỏ, Phụng như Long (Hoàng Kim Long); chi tiết `cong/go88/HOP-DONG-XOC-DIA.md` §4.2.

## 5. Hiện trạng và việc phải sửa

| Game | Lệch đích | Việc | Ai |
|---|---|---|---|
| Lớp tên ảo | Chưa có `CrowdNames`; keep-alive đăng nhập nằm trong director Tài Xỉu (`TaiXiuBotDirector.cs:74, 99-103, 317`), mà director thoát sớm khi bot Tài Xỉu tắt (`:62, :67-71`) | `CrowdNames` (+ `BotAudience.Fullness`) — mã xong trên bot/names, chờ CI; `BotLoginKeeper` trên worker (kind 2 cả kho, 30 phút, chạy cả khi bot Tài Xỉu tắt); quỹ vẫn do `TaiXiuCrowdDirector` giữ — gộp thẳng main; lõi nhóm cất cho game bài | server-17 |
| Tài Xỉu | Bot mặt 77% số lệnh; bơm 40% + im 3 s; top dựa vào bot mặt | §3.2 bước 1–4 | server-17 (lead soát) |
| Sicbo | ✅ XONG — không còn bot ví | Người đua qua `CrowdNames(407, Racers)`, loại quỹ — f7e6ecd LIVE 16/10; khách + ứng viên ghế qua `CrowdNames(407, Seats/Guests)` — ed3e410 LIVE 16/10: Seats 13 / 5,5 phút (mô phỏng 1,79 đổi ghế/ván lúc 21h, 1,78 lúc 4h ≈ Sunwin 1,76; thiếu ứng viên 1,3%; trên id thật 120 phút: trung bình 12,9, thiếu 1,7%), tiền ứng viên đều theo log 20–200 tr, khách đứng rút lại khi chạm 20 tr; Guests 90 / 5 phút; e2e host thật 0 dòng DB cho tên; `CrowdComposeTests` đọc mọi dòng `Crowd__` | server-a2 |
| Baccarat Kim Tài 420 | — (làm mới theo đúng mẫu) | ✅ khuôn Sicbo 407: `CrowdNames(420, Seats 13 / 5,5 phút, Guests 90 / 5 phút, Racers 20)`, đám đông "a" + khán giả `BotAudience` đỉnh 1.000; hình dạng cược là ĐỀ XUẤT (chưa đo live Kim Tài): số đo live Sicbo của họ cửa cùng tính chất (Con/Cái ↔ Tài/Xỉu, Hoà/Đôi ↔ Đôi N), `BaccaratVirtualShape`; e2e host thật 0 dòng DB cho tên (docs/THIET-KE-BACCARAT.md §4.12). Dòng 420 dời tên của 507 một lần lúc ship | làn Baccarat |
| Bầu Cua (game LIVE; bàn ảo chưa ship) | Khách từ roster kind 2 | ĐÃ CÓ trên baucua/vt 6a56c10: sàn cược ghế, chặn khách đứng dưới ứng viên ghế nghèo nhất, tiền ghế 20–200 tr (50 unit + 10 e2e; đột biến sàn và trần đều bị test bắt). CÒN: nối nguồn `CrowdNames(16, ứng viên ghế / khách bàn)` khi lên main; mô phỏng đổi ghế ≈ 0,62/ván; bỏ chốt `NamedActiveGames` (8616c4b); compose `BauCua__Bots__Enabled` viết thẳng + `Crowd__Uses__16__*` cùng một lần ship; giữ Vinh danh ảo + chat | server-69 |
| Xóc Đĩa (lõi đã ship 17f61f2; game 14 MỞ từ 15/10 18:12 UTC theo lời chủ dự án; bàn ảo tắt) | (a) Xếp NGƯỜI THẬT trước — ngược "ai nhiều tiền ngồi" (`XocDiaSeating.cs:11-20`). (b) Khách lấy roster kind 2 (`BotPresence.InGame`). (c) Bàn ảo đòi `NamedActiveGames` có 14. (d) Sàn cược ghế truyền `standingPlayersMoney: 0` | (1) Khách từ `CrowdNames(14, khách bàn, lúc mở ván)`; bỏ `ReadBotsAsync` kind 2, `gamesWithBots` và chốt `NamedActiveGames` ⇒ bàn ảo chỉ còn công tắc `XocDia:Virtual:Enabled`. (2) Ghế theo tiền; người thật nghèo hơn thì đứng (vào 1106). (3) Sàn cược ghế truyền tiền người thật đứng giàu nhất cùng khách đứng giàu nhất. (4) Phòng nhỏ: độ dài phiên khách cho 1–2 đổi ghế/ván. (6) Long: nguồn ghế (b) — `Crowd:Uses:14` Seats 14 / ở 5 phút, Guests 91 / ở 4 phút (giữ 511); đo 300 ván × 33 s, 15.000 tên: Long 1,35 đổi ghế/ván, phòng nhỏ 1,54 lúc đỉnh / 0,66 lúc vắng (~5 khách, ai cũng ngồi); khách đứng Long chặn dưới ứng viên nghèo nhất. Mã e0a877e (nhánh thử, chờ nối lên main). (5) Compose ngày bật: `XocDia__Virtual__Enabled` + dòng `Crowd__Uses__*` cho 14 | server-58 |

**Thứ tự ship:**
1. `CrowdNames` + keep-alive lên worker (server-17).
2. Mỗi game có ghế: bàn ảo kind 3 + dòng `Crowd__Uses__*` trong CÙNG một lần ship.
3. Tài Xỉu: §3.2 bước 1 (ngay), rồi 2, 3, 4.

**Đo nghiệm thu:**
- Sau bước 4 Tài Xỉu: lệnh bot/ngày giảm ~77%; sổ cái chỉ còn người thật + quỹ.
- Hoàn của người thật chỉ còn ở lệnh rất trễ hoặc vượt trần — đo bằng kịch bản lệnh thử của §3.2 bước 3–4 (mốc hôm nay ~9%).
- Top Tài Xỉu khớp 1007: mỗi con số có lệnh thật.
- Game có ghế: 0 dòng DB cho khách; không tên nào ở hai nơi.

## 6. Chủ dự án chốt

**Lần 1 — 16/10, bản v2:** câu 1–6 (cỡ nhóm bot ví; lượt 20 phút + cửa sổ ngồi bàn; tên kind 3 một nơi; tiền ghế theo game/phòng; hũ;
dàn ví).

**🔴 Lần 2 — 16/10, bản v3 — ĐẢO:** bot ví CHỈ cho game bài; game có ghế + Tài Xỉu toàn ảo; Vinh danh cho bot ảo lên ("có người thật nếu
cao hơn bot ảo thì người thật đứng bảng xếp hạng"); cân cửa "bơm vừa" (70% + im 1,5 s); chuyển tiền sau này: admin gắn nhãn bot.
- ⇒ HUỶ từ lần 1: cỡ nhóm bot ví cho game có ghế và Tài Xỉu, cửa sổ ngồi bàn, dàn ví.

**Còn hiệu lực:**
- Đổi ghế như Sunwin: Sicbo 1,76/ván (đo bản ghi 11/10), Bầu Cua 0,62/ván (server-69 đo 15/10); Xóc Đĩa không đo ⇒ 1–2/ván.
- Tên kind 3 một nơi một lúc (`CrowdNames`, công tắc `Crowd__Uses__*`).
- Tiền ghế (nay là tiền ảo): Sicbo 20–200 tr; Bầu Cua 20–200 tr (A); Xóc Đĩa Long 100–200 tr, phòng nhỏ 1–20 tr.
- Số đo Sunwin là điểm xuất phát, không phải khuôn.

**Chốt thêm 16/10 (qua server-17):** chat Tài Xỉu sau khi tắt bot mặt — "Tên đám đông chat"; chủ dự án duyệt server-17 code đại gia ảo
+ top từ lệnh thật (§3.2).

**Chờ khi có:** hũ ở game bài (A/B); thưởng theo bảng xếp hạng (kind 3 không nhận — §1.2); thông báo thắng lớn ở sảnh (đọc từ lượt vào
đại gia đã quyết toán).
