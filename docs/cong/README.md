# Nhiều cổng — một mã nguồn, mỗi cổng chạy riêng

Ngày: 2026-12-12 · Trạng thái: HIỆN HÀNH — cổng là gì, các cổng, họ client, và khuôn tài liệu khi thêm một cổng.

Chủ dự án chốt 2026-12-12: **chung mã nguồn, chạy riêng từng cổng**; làm Hitclub và Go88 trước. Luật: `CLAUDE.md` §9.

## 1. Cổng là gì

- **Cổng** = một bản triển khai của MỘT thương hiệu client: client build riêng, tên miền riêng, PostgreSQL riêng, `.env`
  riêng, tài khoản và sổ cái riêng. Trong mã: `Portal`.
- Hai cổng không bao giờ chung database, sổ cái, tài khoản, khoá hay bí mật. Muốn chạy mỗi Sunwin thì chỉ dựng stack Sunwin;
  thêm Hitclub không đụng dữ liệu Sunwin.
- **Đừng nhầm** với hai thứ cũng từng được gọi là "cổng":
  - **nguồn live**: nhà cái mà ta đọc luồng Dealer cho các game Live (Sunwin, 789Club, HITCLUB, B52, HK79, SXX…), xem
    `../THIET-KE-LIVE.md` và `deploy/live-monitor/`. Đó là nguồn dữ liệu, không phải một bản triển khai của ta;
  - **lối socket** của client: socket cc30, Dual, gf, C5. Tài liệu cũ viết "cổng cc30", "cổng Dual"; chữ viết mới gọi là socket.

## 2. Các cổng

| Cổng | Client (nguồn) | Họ client | Vai trò |
|---|---|---|---|
| Sunwin | `Client/` — repo git riêng | A | Cổng đầu tiên, production. Tài liệu: [`sunwin/README.md`](sunwin/README.md) |
| Hitclub | `H:\out\hitclub_PROJECT` | B | Giai đoạn 1, cùng Go88 — kế hoạch: [`KE-HOACH-HITCLUB-GO88.md`](KE-HOACH-HITCLUB-GO88.md); so luật nhóm A (chung Go88): [`SO-LUAT-NHOM-A.md`](SO-LUAT-NHOM-A.md); đối chiếu nhà cung cấp (chung Go88): [`DOI-CHIEU-NHA-CUNG-CAP.md`](DOI-CHIEU-NHA-CUNG-CAP.md). Tài liệu cổng (phần khác Go88): [`hitclub/README.md`](hitclub/README.md) |
| Go88 | `H:\out\go88_moi_PROJECT` | B | Giai đoạn 1, cùng Hitclub — cùng kế hoạch. Tài liệu cổng, bảng game đời B: [`go88/README.md`](go88/README.md). Hợp đồng dây đời B (Hitclub dùng chung): [`go88/HOP-DONG-DANG-NHAP.md`](go88/HOP-DONG-DANG-NHAP.md) (khởi động, đăng nhập, sảnh), [`go88/HOP-DONG-TAI-XIU.md`](go88/HOP-DONG-TAI-XIU.md), [`go88/HOP-DONG-MINI-SLOT.md`](go88/HOP-DONG-MINI-SLOT.md), [`go88/HOP-DONG-TREN-DUOI.md`](go88/HOP-DONG-TREN-DUOI.md), [`go88/HOP-DONG-POKER.md`](go88/HOP-DONG-POKER.md), [`go88/HOP-DONG-XOC-DIA.md`](go88/HOP-DONG-XOC-DIA.md), [`go88/HOP-DONG-BAU-CUA.md`](go88/HOP-DONG-BAU-CUA.md), [`go88/HOP-DONG-MAU-BINH.md`](go88/HOP-DONG-MAU-BINH.md), [`go88/HOP-DONG-LIENG.md`](go88/HOP-DONG-LIENG.md), [`go88/HOP-DONG-XI-TO.md`](go88/HOP-DONG-XI-TO.md), [`go88/HOP-DONG-PHOM.md`](go88/HOP-DONG-PHOM.md) |
| 789Club | `H:\out\club789_PROJECT` | A (gần Sunwin) | Sau |
| Rikvip · Haywin | `H:\out\rikvip_PROJECT` · `H:\out\haywin_PROJECT` | B (cùng một nhà, khác giao diện) | Sau |
| iWin | `H:\out\iwin_PROJECT` | B | Sau |
| Kclub | `H:\out\kclub_pub_PROJECT` | chưa xác minh | Sau |

Cổng đổi vai trò (bắt đầu làm, lên production) ⇒ sửa bảng này trong cùng commit.

## 3. Họ client "Simms" — đời A, đời B

Mọi client đã đo đều là phương ngữ của cùng một nền tảng nhà cung cấp, "Simms". Điểm chung:
- WebSocket thô;
- phong bì mảng `[type, zone, …]`, với khung đăng nhập `[1,"Simms","","",{…}]` và khung trong phòng `[5,"Simms",roomId,{cmd,…}]`;
- các lối socket riêng: cc30/Mitek qua socket.io, "gf" của Bắn Cá, C5 của game Live.

Nội dung khung đăng nhập khác theo đời:
- Sunwin gửi `{info,signature,pid,subi:true}` (`../HOP-DONG-DANG-NHAP.md` §4.2).
- Hitclub và Go88 gửi `{agentId:"1",accessToken,reconnect:false}` (Go88: `assets/scripts/T592/LoadingScene.ts:616-620`).

- **Đời A** — MessagePack (mặc định) và JSON; Cocos Creator 3.6.3. Sunwin, 789Club.
- **Đời B** — JSON; lớp `WSHandlerBase` / `WSCardGameHandle` / `WSMiniGamesHandle`. Hitclub, Go88, Rikvip, Haywin, iWin. Hitclub và
  Go88 là Cocos Creator 2.4.15, dựng lại từ bản 2.1.3. Engine của Rikvip, Haywin, iWin chưa đo. So sánh chi tiết:
  [`KE-HOACH-HITCLUB-GO88.md`](KE-HOACH-HITCLUB-GO88.md) §2.

Cùng họ không có nghĩa cùng dây: tên ô, mã lệnh và gid là của **từng** client — lấy từ mã client đó, dẫn `file:dòng`
(`CLAUDE.md` §5, §9). Sẵn có để tham khảo: hợp đồng giao thức Go88 của hệ cũ, lập từ bắt gói thật tháng 09/2026, mỗi khẳng định
gắn nhãn [ĐO] (đo trên dây) · [MÃ] (đọc mã client) · [SUY] · [TRỐNG] — `_ke-thua/tai-lieu-cu/GO88-SAMLOC-HOP-DONG.md`,
`GO88-LIENG-HOP-DONG.md`, `GO88-LIENG-GOI-GUI.md`, `GO88-MAUBINH-HOP-DONG.md`, `GO88-BACAY-HOP-DONG.md`, và `PROTOCOL.md` (mô hình
hai tầng của SmartFoxServer mà cả Sunwin lẫn Go88 dùng).

## 4. Thêm một cổng — khuôn tài liệu

Mỗi cổng một thư mục `docs/cong/<cổng>/`, tên chữ thường không dấu (`sunwin`, `hitclub`, `go88`…):

| Tệp | Nội dung |
|---|---|
| `README.md` | Client ở đâu (repo, bản build), họ client, tên miền và stack chạy, các game của cổng (bảng gid của client ↔ họ game của ta), khác biệt dây so với cổng gần nhất |
| `HOP-DONG-<GAME>.md` | Hợp đồng dây của một game, chỉ KHI dây của cổng này khác cổng đã có; giống thì trỏ về tệp cũ, không chép |
| `VA-CLIENT.md` | Nhật ký vá client của cổng (khuôn `docs/VA-CLIENT.md` của Sunwin) |

Thiết kế server của một họ game (`THIET-KE-*`) dùng chung mọi cổng: viết một lần ở `docs/`; cổng nào khác thì ghi phần khác
trong thư mục cổng đó.

Thứ tự khi thêm một cổng:
1. Đọc mã client, lập `README.md` của cổng: bảng gid, khác biệt dây.
2. Kế hoạch, chủ dự án duyệt.
3. Mã sau interface của cổng; test đầu–cuối ở cả hai mã hoá client dùng.
4. Stack riêng, tên miền riêng, triển khai.

## 5. Mã game chuẩn — bảng đăng ký

Server chỉ biết một bộ mã game: **mã chuẩn** (`game_id` trong database, trong sổ cái, trong admin).
- Game có ở Sunwin: mã chuẩn là gid Sunwin, cho mọi cổng ([`KE-HOACH-HITCLUB-GO88.md`](KE-HOACH-HITCLUB-GO88.md) §3.2, phương án A).
  Dây của từng client ánh xạ gid client ↔ mã chuẩn, cả hai chiều.
- **Bản chỉ có ở cổng** (cùng họ game với một game Sunwin, nhưng luật hay máy khác): mã chuẩn = 2000 + gid Sunwin của họ. Bản thứ
  hai như thế của cùng họ: 3000 + gid, và cứ thế.
- Game không có họ nào ở Sunwin (họ mới của cổng): lead cấp từng số trong dải **601–999** (gid Sunwin dừng ở 508; lead chốt 2026-12-17).
  Bản thứ hai của một họ như thế: 2000 + số đó, như trên (vd. 2601).
- Giới hạn kỹ thuật của mã chuẩn, ngoài cột `smallint`: game bàn bài < 4096 (số bể bàn trên dây, `PoolNumber.MostGames`,
  `backend/src/Platform.GameHost/Tables/PoolNumber.cs`); game phòng nhà ≤ 4700 (`HouseRoomId.LastGameId`,
  `backend/src/Platform.Protocol/House/HouseRoomId.cs`). Bản đầu của đợt 17/12 cấp 5001–5004 vượt cả hai, nên đổi sang 601–604.
- Không dùng dải 13xx: đó là mã của các nguồn Live (1305, 1306, 1310, 1311, 1320, 1321, 1330–1335, 1340).
- Mã chuẩn ≤ 32767 (cột `smallint`), không trùng số nào trong `game.game_switch`.
- Gid của client không suy ra mã chuẩn: client đời B dùng cả 7994, 9968, 10109, 129873 (`T642/MessageCardGameHandler.ts:96-113`).
- Lead cổng cấp số và ghi vào bảng dưới trong cùng commit. Migration của làn ghi công tắc game và những gì game cần.

| Mã chuẩn | Họ · bản | Máy / luật | Gid client | Cấp |
|---|---|---|---|---|
| 2001 | Tiến Lên · bản Hitclub/Go88 Đếm Lá | `HeavyBombs` (`Games.TienLen.HeavyBombs`, `HeavyBombsRules`; `TienLenVariants`; host chạy trên mọi cổng, V583 đóng; dây đời B: làn Bàn game bài, B4) | Hitclub, Go88: 1 (trùng gid Sunwin của bản `LightBombs`) | lead cổng 2026-12-14, lead chung xác nhận 14/12 (2000 + 1, gid Sunwin của Tiến Lên) |
| 2002 | Sâm Lốc · bản Hitclub/Go88 | `PairStraights` (`Games.SamLoc.PairStraights`, `PairStraightsRules`) | Hitclub, Go88: 2 (trùng gid Sunwin của bản `FoursOnly`) | lead cổng, 2026-12-13 (2000 + 2, gid Sunwin của Sâm Lốc) |
| 2004 | Mậu Binh · bản Hitclub/Go88 | `ScaledScoops` (`Games.MauBinh.ScaledScoops`, `ScaledScoopsRules`; `MauBinhVariants`; host chạy trên mọi cổng, V580 đóng; dây đời B: đợt 3, nhánh `game/maubinh2004`, [`go88/HOP-DONG-MAU-BINH.md`](go88/HOP-DONG-MAU-BINH.md)) | Hitclub, Go88: 4 (trùng gid Sunwin của bản `FlatScoops`) | lead cổng, 2026-12-14 (2000 + 4, gid Sunwin của Mậu Binh) |
| 2005 | Liêng · bản Hitclub/Go88 (ba vòng cược trọn) | `ThreeBettingRounds` (`Games.Lieng.ThreeBettingRounds`, `ThreeBettingRoundsRules`; `LiengVariants`; host chạy trên mọi cổng, V604 đóng; dây đời B: làn Game bài 2, [`go88/HOP-DONG-LIENG.md`](go88/HOP-DONG-LIENG.md)) | Hitclub, Go88: 5 (trùng gid Sunwin của bản `OneBettingRound`) | lead chung xác nhận 2026-12-14 (2000 + 5, gid Sunwin của Liêng); lead cổng duyệt plan L1/L2 15/12 |
| 2007 | Xì Tố · bản Hitclub/Go88 (không trần tố, tố từ lá thứ ba) | `UncappedThreeStreets` (`Games.XiTo.UncappedThreeStreets`, `UncappedThreeStreetsRules`; `XiToVariants`; host chạy trên mọi cổng, V607 đóng; dây đời B: làn Game bài 2, [`go88/HOP-DONG-XI-TO.md`](go88/HOP-DONG-XI-TO.md)) | Hitclub, Go88: 7 (trùng gid Sunwin của bản `CappedFourStreets`) | lead chung xác nhận 2026-12-14 (2000 + 7, gid Sunwin của Xì Tố; L-X5 của hợp đồng dây); lead cổng duyệt plan X1/X2 15/12 |
| 2008 | Phỏm · bản Hitclub/Go88 | `RisingEats` (`Games.Phom.RisingEats`, `RisingEatsRules`; `PhomVariants`; host chạy trên mọi cổng, V579 đóng; dây đời B: làn Game bài 2) | Hitclub, Go88: 8 (trùng gid Sunwin của bản `FlatEats`) | lead cổng, 2026-12-14 (2000 + 8, gid Sunwin của Phỏm); lead chung xác nhận 14/12 |
| 2009 | Xóc Đĩa · bản Hitclub/Go88 (bàn cố định của bản thường, 7 cửa có Sấp Đôi; không MD5, không hũ) | `SevenGates` (`XocDiaVariants.SevenGates`: bố cục `Gates.All`; bàn, mức, lịch, bảng trả của bản thường gid 9; V585 đóng + V609; host đăng ký ở mọi cổng, khối `XocDiaSevenGatesModule`; dây đời B đã nối 16/12, [`go88/HOP-DONG-XOC-DIA.md`](go88/HOP-DONG-XOC-DIA.md) §18) | Hitclub, Go88: 9 (trùng gid Sunwin của bản `Classic`) | lead cổng đồng ý, lead chung xác nhận 2026-12-14 (2000 + 9, gid Sunwin của Xóc Đĩa bản thường); lead cổng duyệt plan XA/XB/XC 15/12 |
| 2012 | Bầu Cua · bản Hitclub/Go88 (một phòng nhà cái; mini-slot bốn ô, hũ nổ khi bốn ô trùng một con, chia suất với người thật cược cửa đó) | `FourReels` (`Games.BauCua.FourReels`: `BauCuaFourReels`, `ReelLayout.Four`; bàn, mức, lịch, bảng trả của bản thường gid 12; hũ mẫu A bản 2; V640 đóng + V641; host và dây đời B: làn #3 đợt 3, [`go88/HOP-DONG-BAU-CUA.md`](go88/HOP-DONG-BAU-CUA.md)) | Hitclub, Go88: 14 (trùng gid Sunwin của Xóc Đĩa bản `TuLinh`) | lead cổng 2026-12-14 (L-B1: 2000 + 12, gid Sunwin của Bầu Cua bản thường); lead duyệt plan B1–B7 16/12 |
| 2100 | Tài Xỉu · bản MD5 (đời B: nhà cái ăn, md5 công khai trước cược) | `Md5` (`Games.TaiXiu.Md5`, `Md5Settlement`: 2 cửa, ⌊cược × 1,98⌋ gồm vốn, không cân cửa, không phế, nhà cái trả từ quỹ của game; V581 đóng, V582 trang admin; host chỉ đời B; hợp đồng: [`go88/HOP-DONG-TAI-XIU-MD5.md`](go88/HOP-DONG-TAI-XIU-MD5.md)) | Hitclub, Go88: 101, `vgmn_101` (không trùng game nào trong `game.game_switch`) | lead chung cấp 2026-12-14 (2000 + 100, gid Sunwin của Tài Xỉu) |
| 2202 | Kim Cương · bản Hitclub/Go88 | `KimCuongAnyTwo` (`Games.Slots`) | Hitclub, Go88: 202 (trùng gid Sunwin của bản Sunwin) | lead, 2026-12-13; chủ duyệt việc cấp mã cùng plan đợt 1 (13/12) |
| 2204 | Thần Tài · bản Hitclub/Go88 (Wild thay cả Jackpot; 5 Wild 8.000 hoặc hũ khi hũ trả hơn) | `WildPops` (`Games.Slots.ThanTai.WildPops`, `ThanTaiWildPopsMachine`; `SlotMachines.ThanTaiWildPopsGid`; host chạy trên mọi cổng, V608 đóng; chưa có dây đời B: làn Phương ngữ cổng; [`SO-LUAT-NHOM-A.md`](SO-LUAT-NHOM-A.md) §22) | Hitclub, Go88: 204 (trùng gid Sunwin của bản `Classic`) | lead cổng 2026-12-14 (2000 + 204, gid Sunwin của Thần Tài); duyệt plan, cấp V608 15/12 |
| 2400 | Bắn Cá · bản đời B (`ktek_fish_1999`; mini boss Trấn Hải Thần; phòng 4 Đón Lộc Thần Tiền) | `HaiThan`, tên theo mini boss (tên bản Sunwin: `ThiemThu`); `BanCaHaiThanRules.GameId`, V590 đóng (B2a: phòng 1 và 3, lõi tiền chung); chưa có dây đời B: bước B3–B4 ([`go88/HOP-DONG-BAN-CA.md`](go88/HOP-DONG-BAN-CA.md)) | Hitclub, Go88: không có gid số; id sảnh `ktf_1999`, 1031 mang `gmId` "1999" | lead cổng 2026-12-14, lead chung xác nhận (2000 + 400, gid Sunwin của Bắn Cá) |
| 2415 | Keno · bản Hitclub/Go88 (rút 20 bi trong 80, 19 cửa theo tổng, không vé, không hũ; nhà cái trả từ vốn nhà như 415) | `TwentyOfEighty` (`Games.Keno.TwentyOfEighty`, `TwentyOfEightyRules`; tự đủ: không dùng kiểu, bảng hay khoá nào của 415; V690 đóng, V691 trang admin; host chỉ đời B, `KenoTwentyOfEightyHosting`; REST `/keno/`, socket `/ws/keno`, chat `kenoChatPlugin`; hợp đồng: [`go88/HOP-DONG-KENO.md`](go88/HOP-DONG-KENO.md) §13) | Hitclub, Go88: 129873, `vgkn_1003` (không trùng game nào trong `game.game_switch`) | lead chung cấp 2026-12-16 (2000 + 415, gid Sunwin của Keno); lead cổng duyệt plan K1–K8 16/12 |
| 2422 | Xì Dách · bản đời B (chống non tới 21, không bàn solo; cửa phụ Cái Đôi, Con Đôi; đánh biên) | `AutoDrawTo21` (`XiDachVariants.AutoDrawTo21`, bản thứ hai của họ `XiDach` cạnh Xì Hoàng Gia 422; V721 đóng, 6 bàn 4 ghế; dây Ktek trên cửa cc30: bước X3–X4 của [`THIET-KE-XI-DACH-DOI-B.md`](THIET-KE-XI-DACH-DOI-B.md)) | Hitclub, Go88: 7994 (`ktek_rng_7994`; không trùng gid nào trong `game.game_switch`) | lead cổng duyệt 2026-12-16 (2000 + 422, gid Sunwin của Xì Hoàng Gia) |
| 2506 | Aviator · bản Classic (đời B: máy bay trơn, không lông vũ) | `Classic` (`Games.Aviator.Classic`, `ClassicRules`; `AviatorVersions`; host chạy trên mọi cổng, V573 đóng; số của bản ở `game.aviator_version`, V670; dây đời B `AviatorClassic*` trên `MiniGame/aviatorPlugin`, gói 1 ngày 2026-12-16) | Hitclub, Go88: 221 (`T063/GameDefine.ts:40`; không trùng gid Sunwin nào) | lead chốt 2026-12-13 (2000 + 506, gid Sunwin của bản Sun Phụng) |
| 2305 | Tài Xỉu Live · bản đời B (ván từ nguồn live HITCLUB) | `LiveBigSmall` (`Games.TaiXiu.LiveBigSmall`, `TaiXiuLiveBigSmallRules`: 2 cửa, 1,97 gồm vốn, không phế — bước L2b); ván đọc từ trang livestream, mở ở hai cổng từ 26/12/2026 (`cong/THIET-KE-LIVE-DOI-B.md`) | Hitclub, Go88: 10110, `vgmn_110` | lead cổng 2026-12-14, lead chung đồng ý (2000 + 305, gid Sunwin của Tài Xỉu Live); chờ chủ xác nhận |
| 2306 | Xóc Đĩa Live · bản đời B (ván từ nguồn live HITCLUB) | `LiveSevenGates` (`Games.XocDia.LiveSevenGates`, `XocDiaLiveSevenGatesRules`: 7 cửa, bảng ảnh gồm vốn + phế 2 % trên lời — bước L2b); ván đọc từ trang livestream, mở ở hai cổng từ 26/12/2026 | Hitclub, Go88: 10109, `vgmn_109` | lead cổng 2026-12-14, lead chung đồng ý (2000 + 306, gid Sunwin của Xóc Đĩa Live); chờ chủ xác nhận |
| 3001 | Tiến Lên · bản Hitclub/Go88 Miền Nam | `StakeMultiples` (`Games.TienLen.StakeMultiples`, `StakeMultiplesRules`; `TienLenVariants`; host chạy trên mọi cổng, V584 đóng; dây đời B: làn Bàn game bài, B5) | Hitclub, Go88: 11 (`T642/MessageCardGameHandler.ts:91`, Hitclub `T643`; không trùng gid Sunwin nào) | lead cổng 2026-12-14, lead chung xác nhận 14/12 (bản thứ hai của Tiến Lên ở cổng: 3000 + 1) |
| 3012 | Bầu Cua · bản Bonus đời B (ô thưởng công bố sau khi ngừng cược; không hũ) | `Bonus` (họ `BauCua`: bảng ván, ký quỹ, luật của họ cộng ô thưởng `BonusCell`; hai ô mỗi ván, RTP 97 %; V710 đóng, mở ở hai cổng 27/12/2026; dây đời B trên socket mini `bauCuaBonusPlugin`, [`go88/HOP-DONG-BAU-CUA-BONUS.md`](go88/HOP-DONG-BAU-CUA-BONUS.md)) | Hitclub, Go88: 97, `vgmn_97` (`T642/MessageCardGameHandler.ts:120`, Hitclub `T643`:123; không trùng gid Sunwin nào) | lead chung cấp 2026-12-16 (bản chỉ-cổng thứ hai của họ Bầu Cua: 3000 + 12; 2012 đã là `FourReels`) |
| 2303 | Lô Đề Nhanh · bản MD5 đời B (Siêu Tốc MD5: rút và công bố `md5` lúc mở kỳ, admin đặt kết quả cho kỳ kế) | `Md5` (họ `LoDe`, thư mục bản cạnh `Classic` và `SieuToc`; lead cổng duyệt tên 14/12); chưa có mã; migration của làn tạo công tắc ĐÓNG ([`go88/HOP-DONG-LO-DE.md`](go88/HOP-DONG-LO-DE.md) mục 5–8) | Hitclub, Go88: 1005 (`T642/MessageCardGameHandler.ts:109`, Hitclub `T643`), ô sảnh `mn_1005` (`T589/LobbyConstants.ts:56`) | lead chung cấp 2026-12-14, lead cổng báo (2000 + 303, gid Sunwin của Lô Đề Nhanh `lodesieutoc`). Lô Đề đời B (`vgld_1005`) giữ 302 |
| 601 | Bát Môn · họ mới, một bản (4 bánh × 8 cửa; ô X2 một ô mỗi bánh, rút lúc đóng cược, công bố sau COMMIT; hũ mẫu A bản 2, nổ khi 4 bánh cùng một cửa) | họ `BatMon` (`Games.BatMon`: `Wheels`, `Outcome`, `BonusCells`, `Paytable`, `RoundRules`; một bản nên mã ở tầng họ, `BatMonGame.GameId`; V750 đóng; ký quỹ AK 77, tham chiếu RK 39; dây đời B trên socket mini `eightGatesPlugin`, [`go88/HOP-DONG-BAT-MON.md`](go88/HOP-DONG-BAT-MON.md)) | Hitclub, Go88: 99, `vgmn_99` (`EIGHT_GATE`, `T642/MessageCardGameHandler.ts:174`, Hitclub `T643`:172; không trùng gid Sunwin nào) | phiếu lead chung (họ mới); cấp 5001 rồi đổi sang 601 theo dải 601–999 ở trên |
| 602 | Tam Hoa · họ mới, một bản (một bánh 3 cửa, cửa thắng trả 2,94; kết quả rút lúc mở ván, cam kết SHA-256 công bố trước cược, ván bị lái đánh dấu `result_source`; hũ mẫu A bản 2, admin nổ) | họ `TamHoa` (`Games.TamHoa`: `Wheel`, `Commitment`, `JackpotReels`, `Paytable`, `RoundRules`; một bản nên mã ở tầng họ, `TamHoaGame.GameId`; V790 đóng; khách ảo V1130; ký quỹ AK 78, tham chiếu RK 40; dây đời B trên socket mini `dynastyWheelPlugin`, [`go88/HOP-DONG-TAM-HOA.md`](go88/HOP-DONG-TAM-HOA.md)) | Hitclub, Go88: 89, `vgmn_89` (`TAM_HOA`, `T642/MessageCardGameHandler.ts:124`, :197; Hitclub `T643`:118, :180; không trùng gid Sunwin nào) | phiếu lead chung (họ mới); lead cấp 602 và duyệt hợp đồng, kế hoạch TH1–TH8 2026-12-17 |
| 603 | Catte (họ không có ở Sunwin; 2–6 người, 6 lá: bốn vòng tùng, vòng 5 trưng, vòng 6 xổ; ăn trắng 12 lần cược, văng tùng 8 lần cộng 2 mỗi lá A còn giữ) | họ `Catte` (`Games.Catte`; một bản nên mã ở tầng họ, §2 `CLAUDE.md`; host, công tắc V760 và dây đời B: làn Catte + Cào Rùa, [`go88/HOP-DONG-CATTE.md`](go88/HOP-DONG-CATTE.md) §16) | Hitclub, Go88: 18, `vgcg_18` (hợp đồng §1) | lead cấp 2026-12-17 (họ mới của cổng: dải 601–999; phiếu `game-catte-caorua` cấp 5003, đổi vì bàn bài phải < 4096); lead duyệt hợp đồng và kế hoạch 2026-12-17 |
| 604 | Cào Rùa (họ không có ở Sunwin; 2–9 người, 3 lá: Ba Tây > 9 > … > 0, hoà thì rút thêm và so riêng lá vừa rút; người thắng ăn tiền sàn của mọi người; J♥Q♥K♥ được nhà cái trả 3 lần cược) | họ `CaoRua` (`Games.CaoRua`; một bản nên mã ở tầng họ, §2 `CLAUDE.md`; host, công tắc V763 và dây đời B: làn Catte + Cào Rùa, [`go88/HOP-DONG-CAO-RUA.md`](go88/HOP-DONG-CAO-RUA.md) §16) | Hitclub, Go88: 15, `vgcg_15`, bundle `bacay` (hợp đồng §1) | lead cấp 2026-12-17 (họ mới của cổng: dải 601–999; phiếu `game-catte-caorua` cấp 5004, đổi vì bàn bài phải < 4096); lead duyệt hợp đồng 2026-12-17, chân nhà trả của bàn bài (hợp đồng §18) 2026-12-17 |
| 610 | Hắc Hồng · họ mới, một bản (ba lá một bộ 52, chín cửa; đỏ/đen 1:2, sảnh 1:28, đôi 1:5,5, thùng 1:19, mỗi chất 1:1,68 — ảnh luật in trên bàn; ba lá rút lúc mở ván, cam kết SHA-256 công bố trước cược, ván bị lái đánh dấu `result_source`; hũ mẫu A bản 2, admin nổ bằng sảnh đồng chất của chất đã chọn) | họ `HacHong` (`Games.HacHong`: `Deck`, `Outcome`, `Entries`, `Paytable`, `RoundRules`, `Commitment`; một bản nên mã ở tầng họ, `HacHongGame.GameId`; V920 đóng; ký quỹ AK 82, tham chiếu RK 50; dây đời B trên socket mini `redBlackPlugin`, [`go88/HOP-DONG-HAC-HONG.md`](go88/HOP-DONG-HAC-HONG.md)) | Hitclub, Go88: 88, `vgmn_88` (`HAC_HONG`, `T642/MessageCardGameHandler.ts:117`, :180; Hitclub `T643`:117, :178; không trùng gid Sunwin nào) | lead cấp 610 và duyệt hợp đồng, kế hoạch ba gói 2026-12-27 (chat 23 đợt 4) |
| 611 | Cò Quay Nga · họ mới, một bản (ổ quay 6 buồng đúng một viên đạn thật, hai tay súng thay nhau bóp cò từ buồng 1 đến 6, ai trúng buồng có đạn thì thua; 8 cửa: màu 1:2, buồng 1:6 đã gồm vốn, phế 0; kết quả rút lúc mở ván, cam kết SHA-256 công bố trước cược, ván bị lái đánh dấu `result_source`; hũ mẫu A bản 2, admin nổ trên một buồng 1..6) | họ `RussianRoulette` (`Games.RussianRoulette`: `Entries`, `Outcome`, `Paytable`, `RoundRules`, `Commitment`, `JackpotReels`; một bản nên mã ở tầng họ, `RussianRouletteGame.GameId`; V930 đóng, V931 khách ảo, V932 trang admin; ký quỹ AK 83, tham chiếu RK 51; dây đời B trên socket mini `roulettePlugin`, [`go88/HOP-DONG-CO-QUAY-NGA.md`](go88/HOP-DONG-CO-QUAY-NGA.md)) | Hitclub, Go88: 98, `vgmn_98` (`RUSSIAN_ROULETTE`, `T642/MessageCardGameHandler.ts:123`, :196; Hitclub `T643`; không trùng gid Sunwin nào) | phiếu lead chung (họ mới); lead cấp 611 và duyệt hợp đồng, kế hoạch bốn gói 2026-12-27 (chat 24 đợt 4) |

## 6. Cổng chạy game nào — một bảng cho host và admin

Lead cổng chốt khi duyệt plan M4 của Tài Xỉu MD5 (bước 0). Đây là cơ chế chung cho mọi trang admin của game đời B về sau.

- Game mà host chỉ dựng ở một số cổng (hiện có 601 Bát Môn, 602 Tam Hoa, 610 Hắc Hồng, 2100 Tài Xỉu MD5, 2303 Lô Đề Siêu Tốc MD5, 2415 Keno, 2422 Xì Dách AutoDrawTo21 và 3012 Bầu Cua Bonus, ở Hitclub và Go88) nằm trong **một bảng**: `WireDialects.GamesOf`
  (tệp `WireDialect.cs` của `Platform.Infrastructure/Hosting`), một dòng `PortalGames` cho mỗi dây.
- Host game dựng game từ bảng đó (`SocketDialects.AddPortalGames`). Admin đọc cùng bảng: `PortalGames` được đăng ký trong
  `AddPlatformDefaults` cho mọi host, và trả ra ở `GET /api/admin/portal-games`. Không có danh sách thứ hai gõ tay.
- Web admin chỉ hiện trang của game có trong `/api/admin/portal-games`. Chỉ ẩn trên web thì chưa đủ: endpoint của trang game tự kiểm
  `PortalGames.Serves(id)` và trả 404 khi cổng không chạy game đó, nên gọi thẳng API cũng bị từ chối đúng.
- Nghiệp vụ không rẽ nhánh theo tên cổng (§9). Thêm một game chỉ-đời-B: thêm gid vào dòng của dây trong `GamesOf` và một nhánh trong
  `AddPortalGames`. Gid lạ trong `AddPortalGames` ⇒ host dừng lúc khởi động. Dây chưa có dòng ⇒ host và admin dừng lúc khởi động.
- Game mà host dựng ở mọi cổng (công tắc đóng ở cổng không dùng, vd. 2004, 2005, 2007, 2008, 2204, 2506) không vào bảng này.
