# Hợp đồng GÓI GỬI XUỐNG — LIÊNG

> Với MỖI gói server gửi cho client Liêng: từng ô, kiểu, ý nghĩa, và **điều gì xảy ra nếu thiếu**.
> Mỗi ô kèm `tệp:dòng` nơi client ĐỌC ô đó.
>
> Lập 2026-09-22 bằng 3 hướng đọc độc lập + 1 vòng soát lại từng dòng:
> **81 ô**, vòng soát sửa **19 chỗ ghi sai** và tìm thêm **10 ô bị sót**.
>
> Đọc kèm `GO88-LIENG-HOP-DONG.md` (giao thức tổng thể) — tệp này chỉ nói về CHIỀU GỬI XUỐNG.

## Vì sao tệp này tồn tại

Client Go88 **không báo lỗi khi thiếu ô**. Ba kiểu hỏng, không kiểu nào có dòng log:

1. **Ném TypeError giữa chừng** — `WSHandlerBase.onWsReciveMessage` không có `try/catch`, nên
   khung chết giữa chừng và mọi việc sau trong khung đó mất. Triệu chứng thường là **treo bàn**,
   phải thoát game vào lại.
2. **Lọt qua chốt vì so sánh với `undefined`** — ví dụ `0 != undefined` là **true** trong
   JavaScript, nên ô `pi` bị bỏ trống sẽ làm bộ lọc "ai đang chơi" mất tác dụng hoàn toàn.
3. **Vẽ ra rác** — `formatMoneyNumber(undefined)` in "NaN" ngay dưới avatar, `getSpriteFrame("")`
   trả `null` nên hộp điểm hiện ra **trống trơn**.

Nên: **ô nào ghi BẮT BUỘC thì phải gửi, kể cả khi thấy vô nghĩa.**

---

```
====================================================================================================
NHOM: chia-bai
====================================================================================================

### cmd 708  READY_DEAL_CARD
    Gui cho CA BAN (broadcast trong room) ngay truoc khi chia bai, de chay thanh dem nguoc 'sap chia'. Xu ly INLINE ngay trong switch tai C:/Reverse/go88/assets/scripts/L00/LiengController.js:299-304, KHONG co ham onReceive* rieng. Client chi doc DUNG MOT o tu goi nay: T. Khong doc ps, khong doc lpi, khong doc uid.

  - T            int (MILI GIAY)              [BAT BUOC] (CHAC)  @LiengController.js:301
      nghia : Thoi gian dem nguoc truoc khi chia bai. Client chia 1000 roi day vao GameController.startBetting(t) -> CardGameTableController.startBetting(t, 7): setProgress(t/7) roi RunActionProgress(t, 0). Mau so 7 la HARDCODE, nghia la thanh bar duoc chuan hoa theo 7 giay -> gia tri thiet ke cua Go88 gan nhu ch
      thieu : THIEU (undefined): n.T/1e3 = NaN. Chot chan `if (!(t <= 0))` tai GameController.js:985 cho NaN LOT QUA (NaN<=0 la false). Vao ActionProgressTo.RunActionProgress(NaN,0): actionTIme=NaN nen dieu kien dung `countTime > actionTIme` KHONG BAO GIO dung -> isRuning ket true VINH VIEN, progress = NaN (thanh bar dung hinh/bien mat), va node countDownActionProgressTo ket active mai. Hau qua day chuyen: host


### cmd 700  DEAL_CARDS
    Chia bai. Xu ly tai LiengController.js:563 dealCards(e, i), va o cuoi ham goi setOtherPlayerCards(i) (LiengController.js:670 -> than ham 672-747). Vi o `cs` la bai RIENG cua nguoi nhan nen goi nay PHAI ca nhan hoa theo tung nguoi (unicast / personalize per-connection), KHONG duoc broadcast mot ban giong nhau. Toan bo o duoc doc tu goi nay da liet ke het duoi day — toi da grep vet can moi truy xuat

  - cs           int[] (do dai PHAI = 3)      [BAT BUOC] (CHAC)  @LiengController.js:588
      nghia : Ba la bai CUA RIENG NGUOI NHAN goi nay, dang ordinal. KHONG phai bai ca ban. Doi thu chi duoc dung 3 la up (LiengController.js:711-717), bai that cua ho den sau qua 709 FLIP_CARDS / 702 FINISH_GAME. Client gan `_thisPlayerView.isPlaying = cs.length > 0`, tuc la CHINH O NAY quyet dinh 'toi co choi va
      thieu : THIEU (undefined): `o.length` nem TypeError ngay tai dong 592. Luc do this.reset() (dong 565) da chay xong va toan bo UI da bi don trang (readyBtn/startBtn/betListView/listBtnMain tat het, dong 572-586), con `this._dangPhatBai` van = true (dong 576). Ban DUNG HINH TRANG: khong bai, khong nut, va vi _dangPhatBai ket true nen checkShowButtonStartGameWhenUserReady (GameController.js:709) khong bao gi
  - lpi          string[] (mang UID, KHONG phai so ghe / khong phai int) [BAT BUOC] (CHAC)  @LiengController.js:601
      nghia : Danh sach nguoi dang choi van nay. Bang chung day la UID chuoi: dong 596 goi this.getPlayer(lpi[l]), ma getPlayer(t) = this.AllPlayers[t] (GameController.js:456-458), con AllPlayers duoc dat khoa bang this.AllPlayers[m.userID] = m (GameController.js:520). Cong dung THAT chi co mot: locPlayingPlayer(
      thieu : THIEU (undefined): `i.lpi.length` nem TypeError tai dong 595 — dung dung hinh trang nhu truong hop thieu cs (reset() da chay, _dangPhatBai ket true). | GUI RONG []: this.players chi con MINH TOI, toan bo doi thu bi day vao pendingJoinPlayers va BIEN MAT khoi ban, du ho van co trong ps. | CHUA UID LA: AllPlayers[uid] = undefined, push undefined o dong 596 nhung bi locPlayingPlayer loc bo o dong 601
  - ps           object[] (mang trang thai tung nguoi) [BAT BUOC] (CHAC)  @LiengController.js:676
      nghia : Doc trong setOtherPlayerCards(i), duoc goi o dong 670 — cau LENH CUOI CUNG cua dealCards, sau ca t.prototype.dealCards.call(...) o dong 669. Dung de: dung bo bai up cho doi thu, bat/tat va do chip cuoc tren ban, va boi den bai nguoi da up bai. 🔴 PHAI CHUA CA DONG CUA CHINH NGUOI NHAN: dong 681-683 t
      thieu : THIEU (undefined): `t.ps.length` nem TypeError tai dong 676. Loi nay no SAU khi bai cua minh da bay ra (dong 663-665) va sau base dealCards (dong 669), nen trieu chung rat danh lua: minh thay bai minh binh thuong, nhung khong doi thu nao co bai up, khong ai co chip cuoc. Nang hon: dong 743 `this._dangPhatBai = false` khong bao gio chay -> _dangPhatBai ket true -> tu do ve sau nut Bat dau cua chu b
  - ps[].pi      bool (hoac int 0/1)          [BAT BUOC] (CHAC)  @LiengController.js:687
      nghia : 'Nguoi nay co choi van nay khong'. Bo loc duy nhat cua vong lap: dong 687 `if (0 != o.pi)`. Chi dong nao qua duoc moi duoc dung tableBetUI, bo bai up va dem nguoc.
      thieu : THIEU (undefined): KHONG crash, nhung `0 != undefined` trong JS la TRUE — dong van lot qua bo loc. Tuc la pi mat tac dung hoan toan: nguoi dang dung xem / da roi van van duoc phat bo bai up, van duoc hien chip cuoc va van chay dem nguoc 10s tren ghe ho. Vi vay backend PHAI gui pi = 0/false tuong minh cho moi nguoi khong trong van, khong duoc bo trong. (Vong lap 676-680 cung doc pi nhung mang no du
  - ps[].uid     string                       [BAT BUOC] (CHAC)  @LiengController.js:688
      nghia : Dinh danh nguoi choi cua dong nay. Dung 3 viec: (1) dong 688-690 tra ra PlayerView va indexPos de lay dung o chip cuoc; (2) dong 706 so voi _thisPlayerView.userID de biet 'dong nay la toi' ma BO QUA viec dung bo bai up; (3) dong 710 lam KHOA cho this.mapCardSet — khoa nay ve sau duoc 709 FLIP_CARDS 
      thieu : THIEU hoac SAI/LA: getPlayer(a) tra undefined -> `s.indexPos` nem TypeError ngay dong 690, gay giua chung — hau qua y het truong hop thieu ps (_dangPhatBai ket true, nut Bat dau chet). | UID DUNG NHUNG LECH DINH DANG so voi luc join (vd khac hoa thuong): khong crash (localeCompare chi khac 0) nhung mapCardSet bi dat khoa sai -> lat bai o 709 va boi den o disableCardFoldByUID nham vao con so khong:
  - ps[].cb      number (TUYET DOI, khong phai phan vua them) [BAT BUOC] (CHAC)  @LiengController.js:694
      nghia : Tien cuoc TICH LUY cua nguoi do tren ban tai thoi diem chia bai (o Lieng luc nay = tien ga/ante). Day la cho re NHANH ANTE ma nhiem vu hoi. Dong 694 dung `void 0 == o.cb` — so sanh LONG LEO, nen CA undefined CA null deu roi vao nhanh tu tru. NHANH A (cb vang/null, dong 695-696): r.setMoney(this.bet)
      thieu : 🔴 KHUYEN NGHI: LUON GUI cb TUONG MINH (nhanh B). Ly do cu the: Nhanh A co 3 cho hong. (1) Neu tien ga that cua server khac `b` cua ban thi hien thi LECH HAN so cai, khong co gi keo lai. (2) Nhanh A GHI DE _money (s.setMoney(s._money - this.bet)) nen goi 700 bi gui lai / phat lai luc ket noi lai se TRU TIEN GA HAI LAN tren man hinh. (3) _money chinh la bien client dung de tu quyet dinh duoc cuoc ba
  - ps[].pS      int (ELiengPlayState: 1 FOLD, 2 CALL, 3 CHECK, 4 RAISE, 5 ALL_IN, 6 TURN — GameDefine.js:154-161) [tuy chon] (CHAC)  @LiengController.js:738
      nghia : Trang thai nguoi choi. O thoi diem CHIA BAI client chi so no voi DUNG MOT gia tri: dong 738 `if (o.pS == ELiengPlayState.FOLD)` -> disableCardFoldByUID(uid) boi den bo bai cua nguoi da up bai. Cac gia tri con lai khong duoc doc o day (chung duoc doc o 701/702).
      thieu : THIEU: khong crash (`undefined == 1` la false), chi la khong ai bi boi den. Vo hai o van MOI vi chua ai up bai. NHUNG BAT BUOC phai co khi goi 700 duoc dung de DONG BO LAI van dang danh do (nguoi choi ket noi lai giua van): thieu pS thi nguoi da up bai van hien bai sang binh thuong, nhin nhu con trong van — sai thong tin nghiem trong ma khong co dau hieu bao. | Luu y an toan: disableCardFoldByUID 

  -- NHIP THOI GIAN --
   * 708: thoi gian dem nguoc do SERVER quyet dinh qua o T (mili giay), nhung thanh bar duoc chuan hoa theo 7 GIAY HARDCODE — CardGameTableController.js:272-278 nhan (t, 7) va lam setProgress(t/7); lenh goi la GameController.js:991 `this.cardGameTableCont
   * 708: dem nguoc chi hien khi this.players.length >= 2; duoi 2 thi client tu goi stopProgressStartGame() an bar — GameController.js:986-990.
   * 700: dem nguoc sau khi chia bai cua CHINH MINH = 10 giay, HARDCODE trong client — LiengController.js:611 `this._thisPlayerView.startCountDown(10)`.
   * 700: dem nguoc sau khi chia bai cua MOI NGUOI CHOI KHAC = 10 giay, HARDCODE — LiengController.js:702 `s.startCountDown(10)` (chi chay khi tham so e=true, tuc la luong chia bai binh thuong; setOtherPlayerCards(t, false) la luong dong bo lai khong co d
   * 700: hoat canh bai bay — tre 0.05s * chi_so_la (LiengController.js:647), bay 0.15s (dong 646), cho 0.4s (dong 649), roi phong to 0.15s (dong 654-657). Tam che den + node 'cham de lat' chi bat sau ~0.55s va isFinishDealCard moi thanh true o do — Lieng
   * 700: o chat bi khoa luc chia bai va tu mo lai sau DUNG 1 giay — LiengController.js:666-668 scheduleOnce(..., 1).
   * 701 (ngoai nhom nay, nhung la nhip ke tiep): dong ho luot = 20 giay HARDCODE — LiengController.js:881 `this.getPlayer(o).startCountDown(20)`.
   * Ca 708 va 700 deu KHONG mang ID phien/so thu tu van. Client khong co cach nao phat hien mot goi 700 bi lap hay den muon.
  -- CHUA RO --
   ? Gia tri T thuc te Go88 gui cho 708 la bao nhieu? Mau so 7 hardcode trong startBetting(t, 7) manh me goi y 7000 ms, nhung day la SUY RA tu cau truc code chu toi khong co ban bat goi live de xac nhan. Can chu du an bat goi, hoac chot mot con so.
   ? 700 duoc gui UNICAST cho tung nguoi hay BROADCAST ca phong voi `cs` ca nhan hoa? Cau truc client BAT BUOC `cs` phai rieng tung nguoi nhan (neu khong la lo bai ca ban), nhung tang truyen tai Simms co ho tro gui payload khac nhau cho tung ket noi trong
   ? `cb` tai thoi diem chia bai nen bang RIENG tien ga, hay ga + tien to mu (neu Lieng Go88 co vong cuoc mu truoc khi lat)? dealCards khong phan biet hai thu nay, no chi do nguyen so len chip. Can chot nghiep vu.
   ? Co phai backend nen ban kem mot goi cap nhat tien (m / chip tren ban) ngay sau 700 khong? 700 KHONG mang o `m` nao ca; kenh sua tien gan nhat la 701 CHANGE_TURN qua fP.m (LiengController.js:905). Neu co kich ban van bat dau ma 701 den muon (vd nguoi 
   ? `pi` tren day la bool hay int? Client doc ca hai kieu deu chay (`0 != o.pi` va `if (t.ps[n].pi)`), luong join doi xu voi no nhu bool-ish (GameController.js:478, 495). Khong the suy ra kieu that tu code. Chon mot kieu roi giu nhat quan.
   ? gS = 5 nghia la gi ve phia server? Enum GameState cua client chi co 0 WAITING / 1 PLAYING / 2 VIEWING (MessageCardGameHandler.js:255-259) con luong join lai dac cach so 4 (GameBaseController.js:81-83 va 127). Day la BAY THAT: LiengController.js:684 `

  ##### SOAT LAI #####
  -- O GHI SAI --
   ! cmd 700 . ps[].uid — cau "khoa nay ve sau duoc 709 FLIP_CARDS dung (dong 551)": SAI SO DONG va SAI LUONG. Dong 551 (`var E = this.mapCardSet.get(S)`) nam trong `onJoinRoomPlaying` (C:/Reverse/go88/assets/scripts/L00/LiengController.js:443-562), thuoc khoi phat lai bai da lat khi VAO BAN / KET NOI LAI — no duyet `ps[].fc` (dong 5
     DUNG: 709 FLIP_CARDS doc mapCardSet tai C:/Reverse/go88/assets/scripts/L00/LiengController.js:1172, trong `onReceiveFlipCards` (than ham 1158-1178, duoc goi tu switch dong 306). Goi 709 chi co HAI o: `uid` (dong 1159) va `cs` (dong 1160, mang), va client c
   ! cmd 700 . cs — phan KIEU "int[] (do dai PHAI = 3)": SAI KIEU, va tu mau thuan voi chinh o do. Cung o nay viet `_thisPlayerView.isPlaying = cs.length > 0` (dong 592) — tuc la do dai 0 la hop le va CO Y NGHIA. Ghi "PHAI = 3" se dan backend toi cho gui 3 la cho MOI nguoi nhan goi 700 (ke ca nguoi dang xe
     DUNG: cs la o BAT BUOC tren MOI ban gui di, kieu int[]: do dai 3 cho nguoi CO trong van, do dai 0 (`[]`) cho nguoi trong phong khong choi van nay. Thieu han o (undefined/null) thi dong 592 `o.length` nem TypeError — ca `dealCards` chet giua chung: khong xe
   ! cmd 700 . lpi — cau "Cong dung THAT chi co mot: locPlayingPlayer(lpi) tai dong 601": SAI NGHIA (noi thieu mot cong dung chiu luc). `locPlayingPlayer` khong chi xep cho ngoi: no ghi `this.playersPlaying` (C:/Reverse/go88/assets/scripts/L00/GameController.js:980-981). 68 dong sau, dong 669 `t.prototype.dealCards.call(this, e, i)` chay 
     DUNG: lpi co HAI cong dung: (1) locPlayingPlayer (dong 601) dung lai this.players / pendingJoinPlayers / playersPlaying va goi updateViewPostions(false,true) — xep lai cho ngoi ca ban; (2) qua playersPlaying, no la mot trong hai duong dat `state = PLAYING`
   ! cmd 708 . T — chuoi goi "day vao GameController.startBetting(t) -> CardGameTableController.startBetting(t, 7)": SAI NGHIA: mo ta chuoi goi nhu vo dieu kien. GameController.startBetting (C:/Reverse/go88/assets/scripts/L00/GameController.js:984-996) co HAI chot chan truoc khi toi CardGameTableController: dong 985 `if (!(t <= 0))` va dong 986 `if (this.players.le
     DUNG: T > 0 la BAT BUOC: T = 0 (hoac am) thi dong 985 chan sach, khong co thanh dem nguoc nao hien ra va cung khong co loi — hong im lang dung nghia. Neu thieu han o T thi `undefined/1e3 = NaN`, NaN vuot duoc dong 985, roi `setProgress(NaN)` (CardGameTable
  nhan xet: KET LUAN NGAN: khong co o nao bi bo sot. Co 4 cho ghi sai (3 o cmd 700, 1 o cmd 708), deu la sai nghia/sai so dong chu khong sai ten o.

CACH TOI XAC MINH TINH DAY DU (de ban tin vao mang oBiSot rong):
- cmd 708: quet moi truy xuat `n.` trong toan bo than `onReceiveMessage` (C:/Reverse/go88/assets/scripts/L00/LiengController.js:278-308) — chi ra dung hai: `n.mgs` (cua case ERROR_MESSAGE, dong 281) va `n.T` (dong 301). Hai lenh con lai cua case 708 (dong 302 `checkShowButtonStartGameWhenUserReady`, dong 303 `CheckForceUpdateByGameScene`) deu khong nhan tham so, khong the doc goi.
- cmd 700: que

====================================================================================================
NHOM: luot-va-lat
====================================================================================================

### cmd 701  CHANGE_TURN — chuyển lượt
    Server gửi cho CẢ BÀN (mọi người trong phòng, kể cả người đang xem). Đường đi thật: WSHandlerBase.onWsReciveMessage → WSCardGameHandle.onReceiveMessage → MainGameViewModel.onReceiveMessage → LiengController.onReceiveMessage (C:/Reverse/go88/assets/scripts/L00/LiengController.js:278-306, case ở dòng 288-289) → LiengController.changeTurn(cmd, payload) (dòng 869). Tham số thứ 3 `n` để undefined ⇒ n=f

  - cmd          int = 701                    [BAT BUOC] (CHAC)  @LiengController.js:288
      nghia : Định tuyến. Giá trị 701 lấy từ LiengMessageHandler.js:61 (t[t.CHANGE_TURN = 701]). Không đụng dải Global_Message (MessageCardGameHandler.js:205-254) nên không va lệnh khung.
      thieu : switch ở LiengController.js:279 không khớp case nào ⇒ khung bị nuốt im lặng, bàn đứng hình.
  - tP           object                       [BAT BUOC] (CHAC)  @LiengController.js:878
      nghia : "Turn Player" — người ĐƯỢC ĐI TIẾP (lượt mới). Client chỉ kiểm tra `void 0 != i.tP` rồi lấy đúng một ô con là uid.
      thieu : Biến cục bộ `o` giữ nguyên chuỗi rỗng "" (khai báo dòng 877). Hậu quả dây chuyền: (1) dòng 881 không chạy ⇒ KHÔNG AI có vòng đếm ngược 20 giây; (2) dòng 940 `userID.localeCompare("")` != 0 ⇒ không auto-gửi; (3) dòng 961 cũng != 0 ⇒ rơi vào else 968-972 ⇒ listBtnMain.active = false cho MỌI NGƯỜI ⇒ KHÔNG AI THẤY NÚT Theo/Xem/Tố/Úp. Bàn treo cứng cho tới khi server tự ép hết giờ. Đây là ô chết người 
  - tP.uid       string                       [BAT BUOC] (CHAC)  @LiengController.js:879
      nghia : ID người tới lượt. Dùng 3 chỗ: gán vào `o` (879), bật đếm ngược 20s cho đúng người (881), và so với chính mình để bật bảng nút + auto-gửi (940, 961).
      thieu : Nếu thiếu hẳn: `o` = undefined ⇒ dòng 881 this.getPlayer(undefined) trả undefined ⇒ .startCountDown ném TypeError. Đường WebSocket KHÔNG có try/catch (WSHandlerBase.js:440 onWsReciveMessage) nên ngoại lệ thoát ra khỏi onmessage: toàn bộ phần còn lại của changeTurn (tức TẤT CẢ xử lý fP: trạng thái, chip, tiền, nút) bị bỏ ⇒ hỏng im lặng, chỉ có console log. Nếu uid là người KHÔNG còn trong AllPlayer
  - fP           object | KHÔNG GỬI           [tuy chon] (SUY_LUAN)  @LiengController.js:884
      nghia : "From Player" — người VỪA HÀNH ĐỘNG xong (không phải người tới lượt). Ô này CÓ CHỦ Ý VẮNG MẶT ở khung 701 đầu vòng cược. Khi vắng: nhánh else 954-957 gọi flipAllCard() (nếu isDidFlipAllCard=false) ⇒ ngửa 3 lá bài của chính mình và BẬT btnFlipCard (dòng 784) — tức nút "lật 1 lá cho cả bàn xem" (nguồn
      thieu : Nếu backend LUÔN kèm fP (kể cả khung mở vòng): nhánh 954-957 không bao giờ chạy; nút mặc định của người đi đầu thành Theo thay vì Xem (vì rơi xuống 940 với maxBet=0 ⇒ thực ra vẫn ra Xem, nhưng đường đi khác); và btnFlipCard chỉ còn trông vào callBackCardFlip (759-760, đếm đủ 3 lá animation) — nếu animation lật bị bỏ qua thì nút lật bài KHÔNG BAO GIỜ hiện ⇒ tính năng 709 chết câm. Ngược lại nếu ser
  - fP.uid       string                       [BAT BUOC] (CHAC)  @LiengController.js:886
      nghia : ID người vừa hành động. Dùng để: so với chính mình khi Úp bài (890), tra PlayerView để gắn trạng thái + tắt đếm ngược (894-896), và làm xám bộ bài khi Úp (898 → disableCardFoldByUID 857-867).
      thieu : getPlayer(undefined) → undefined → dòng 895 h.setLiengStatus ném TypeError ⇒ mất toàn bộ phần còn lại của khung (chip, tiền, nút, auto-gửi). Nếu uid là người CHƯA được chia bài mà pS=1 (Úp): dòng 898 → 861 this.mapCardSet.get(uid).listCardNodes, mapCardSet chỉ có người được chia (dựng ở 709-710) ⇒ .listCardNodes trên undefined ⇒ cùng cú ném.
  - fP.pS        int, ELiengPlayState 1..5    [BAT BUOC] (CHAC)  @LiengController.js:889
      nghia : Trạng thái hành động vừa rồi. 1 FOLD(Úp), 2 CALL(Theo), 3 CHECK(Xem), 4 RAISE(Tố), 5 ALL_IN(Tất tay) — GameDefine.js:154-161. Điều khiển 5 việc: (a) 890: nếu là TÔI và =1 thì isUpBai=true + ẩn btnFlipCard (tôi úp rồi thì không lật bài được nữa); (b) 895: vẽ bong bóng chữ qua PlayerStatusUI.setLiengS
      thieu : pS = undefined: setLiengStatus(undefined) → undefined-1 = NaN, NaN>=5 là false nên qua cửa 65 → listStringText[NaN] = undefined → label.string hiện "undefined" trên đầu người chơi. Đồng thời 928 sai hết ⇒ CHIP KHÔNG BAY, tableBetUI.money không cập nhật ⇒ mọi so sánh mức cược các lượt sau lệch vĩnh viễn. pS = 6 (TURN): cửa PlayerStatusUI.js:65 (6-1 >= 5) chặn ⇒ bong bóng GIỮ NGUYÊN chữ cũ, không hi
  - fP.cb        number (tiền)                [BAT BUOC] (CHAC)  @LiengController.js:887
      nghia : Mức cược TÍCH LUỸ CẢ VÁN của người vừa đi (client gán tuyệt đối, không cộng dồn). Bốn chỗ dùng: (1) 901 — nếu pS != FOLD thì this.currentBet = cb, và currentBet là cơ sở tính tiền cần bỏ thêm khi Tố (onBtnToClicked:1221 `currentBet - this._thisPlayerView.tableBetUI.money`) và danh sách mức tố (1235-
      thieu : Thiếu cb: currentBet = undefined ⇒ 915 `undefined - x >= y` = false ⇒ nút Tố bật cả khi không đủ tiền; maxBet không bao giờ tăng (undefined > maxBet = false) ⇒ dòng 941 luôn chọn nhánh else ⇒ CLIENT HIỆN NÚT "XEM" TRONG KHI PHẢI "THEO" ⇒ người chơi bấm 710 CHECK, server từ chối, kẹt lượt tới hết giờ. Gửi cb GIẢM (không đơn điệu tăng): dòng 933 f <= 0 ⇒ nhánh 934 không chạy ⇒ tableBetUI.setMoney KH
  - fP.m         number (tiền)                [BAT BUOC] (CHAC)  @LiengController.js:888
      nghia : Chip CÒN LẠI TRÊN BÀN của người vừa đi, SAU khi đã trừ tiền cược. Chỉ nạp khi n==0 (khung 701 thật; khung 702 gọi lại với n=true thì bỏ qua): dòng 904-906 h.setMoney(m) → PlayerView.js:396-404 ghi nhãn tiền, _money và playerModel.BuyIn. _money sau đó dùng ở 907-913 (đếm số người KHÁC đã hết chip) và
      thieu : setMoney(undefined): nhãn tiền dưới avatar thành chuỗi rỗng/NaN, _money = undefined, và playerModel.BuyIn = undefined (nên lần vẽ lại/reconnect sau cũng sai). Kéo theo: 909 `0 == undefined` false ⇒ không bao giờ đếm được người hết chip ⇒ luật ẩn nút Tố khi cả bàn all-in (922-926) chết; 915 `>= undefined` false ⇒ nút Tố bật sai. Lưu ý một dị thường của bản gốc phải GIỮ NGUYÊN: vòng 907-913 duyệt th
  - fP.dn        string                       [tuy chon] (CHAC)  @LiengController.js:1013
      nghia : Tên hiển thị. KHÔNG ĐƯỢC ĐỌC trong changeTurn — phép tra toàn tệp cho `.dn` chỉ ra 2 chỗ: LiengController.js:1013 (câu lệnh rỗng trong finishGame, kết quả bị vứt) và 1053 (cũng bị vứt trong biểu thức dấu phẩy của updatePotFinishGame). Client lấy tên từ PlayerView đã dựng lúc vào bàn.
      thieu : Không có hậu quả nào ở gói 701. Bỏ được. Ghi ra đây để backend khỏi mất công bịa và khỏi tưởng là thiếu.
  - fP.rM        number (tiền)                [tuy chon] (CHAC)  @LiengController.js:1098
      nghia : Ví THẬT ngoài bàn. KHÔNG được đọc trong changeTurn (khối destructure 885-889 chỉ lấy uid/cb/m/pS). Chỉ có tác dụng ở cmd 702: updateUserFinishGame dòng 1098 `a = t.rM` rồi 1112 `r._realMoney = a`; _realMoney mới là thứ chặn ngồi tiếp ở dòng 1365 (`_realMoney < this.bet`).
      thieu : Ở 701: không ảnh hưởng. Nhưng nếu backend suy ra "701 không cần rM nên 702 cũng không" thì _realMoney = undefined ⇒ kiểm tra 1365 sai ⇒ người hết ví thật vẫn được giữ chỗ / hoặc ngược lại bị đá oan. Ở 701 cứ bỏ, ở 702 BẮT BUỘC.


### cmd 709  FLIP_CARDS — lật một lá cho cả bàn xem
    Hai chiều dùng CHUNG một hình dạng. Client gửi lên: {cmd:709, cs:[mã_lá]} — LiengMessageHandler.js:157-168 requestFlipCard đẩy đúng 1 mã vào mảng rồi gọi requestFlipListCard. Server phát lại cho CẢ BÀN: {cmd:709, uid, cs:[mã_lá]}. Đường nhận thật: LiengController.js:303-304 → onReceiveFlipCards(payload) ở dòng 1158. (LiengMessageHandler.receiveMessage là mã chết: case FLIP_CARDS ở dòng 110 đã bắt 

  - cmd          int = 709                    [BAT BUOC] (CHAC)  @LiengController.js:303
      nghia : Định tuyến; 709 lấy từ LiengMessageHandler.js:63.
      thieu : Không khớp case nào ở LiengController.js:279 ⇒ nuốt im lặng, lá bài không bao giờ ngửa cho bàn.
  - uid          string                       [BAT BUOC] (CHAC)  @LiengController.js:1159
      nghia : Người vừa lật. Client so `this._thisPlayerView.userID.localeCompare(uid) == 0` để rẽ nhánh MÌNH (1162-1170) hay NGƯỜI KHÁC (1171-1176).
      thieu : uid undefined: localeCompare(undefined) so với chuỗi "undefined" ⇒ khác 0 ⇒ rơi nhánh người khác ⇒ mapCardSet.get(undefined) = undefined ⇒ cửa 1173 chặn ⇒ KHÔNG CRASH nhưng KHÔNG AI THẤY GÌ. Hỏng im lặng hoàn toàn. Nguy hiểm hơn: nếu uid sai người, lá bài ngửa trên tay NGƯỜI KHÁC.
  - cs           array<int>                   [BAT BUOC] (CHAC)  @LiengController.js:1160
      nghia : Mảng mã bài. Client chỉ kiểm tra `0 != cs.length` (1161) rồi ở nhánh người khác lấy ĐÚNG PHẦN TỬ ĐẦU `cs[0]` (1174). Mỗi khung 709 = ĐÚNG MỘT LÁ. Mã lá là ordinal chuẩn bộ bài (rank-1)*4+suit, Liêng giữ At = 1.
      thieu : cs = undefined hoặc null ⇒ dòng 1161 `.length` trên undefined ném TypeError; không có try/catch trên đường WS (WSHandlerBase.js:440) ⇒ khung chết, không ai thấy lá lật, không báo lỗi. cs = [] ⇒ cửa 1161 chặn ⇒ im lặng không làm gì, KỂ CẢ với chính người lật (nên nút vẫn còn, người chơi bấm lại). Gửi 2 lá trong một khung ⇒ lá thứ hai bị VỨT (chỉ đọc cs[0]) nhưng server lại tưởng đã lật 2 ⇒ lệch đếm
  - cs[0] — nhánh NGƯỜI KHÁC int (mã bài)                 [BAT BUOC] (CHAC)  @CardSet.js:561
      nghia : Vẽ vào CardSet úp của người đó: mapCardSet.get(uid) (dựng lúc chia bài, LiengController.js:709-710) rồi n.flipCard(cs[0]) → CardSet.js:561-568. BẪY CẤU TRÚC: flipCard tăng flipIndex TRƯỚC khi dùng, mà getCardSet luôn gọi reset() (LiengController.js:354-362) đặt flipIndex = 0 (CardSet.js:86). ⇒ lá lậ
      thieu : Sai mã ⇒ sai mặt bài, im lặng (setTextureWithCode chỉ tra atlas). Gửi quá 2 khung 709 cho cùng một người ⇒ khung thứ 3 trở đi bị CardSet.js:562 nuốt, không lỗi, nhưng server và client lệch nhau về số lá đã lộ. Nếu uid đó không có trong mapCardSet (chưa được chia bài / đang ngồi xem) ⇒ cửa 1173 chặn ⇒ im lặng.
  - cs[0] — nhánh CHÍNH MÌNH int (mã bài, KHÔNG ĐƯỢC ĐỌC) [BAT BUOC] (CHAC)  @LiengController.js:1163
      nghia : Với người lật, client KHÔNG dùng giá trị trong cs — nó chỉ cần cs không rỗng. Lá nào được đánh dấu là lấy từ this.flipCardIndex (chỉ số lá người chơi vừa bấm trong popup, gán ở 1314). Việc làm: totalCardShow++ (1164), setCardSelected(true) (1165), tắt tương tác + làm đen lá trong popup (1166-1167), 
      thieu : 🔴 BẪY NẶNG NHẤT CỦA GÓI NÀY: nếu server phát 709 cho chính người lật HAI LẦN, lần thứ hai flipCardIndex đã bị đặt về -1 ⇒ dòng 1163 `this.listCardScripts[-1].isSelected` ném TypeError ⇒ khung chết, và mọi xử lý sau trong khung đó mất. Mà client CÓ ĐƯỜNG gửi trùng: onBtnFlipCardClicked (1299-1305) chỉ chặn bằng `flipCardIndex != -1 && totalCardShow <= 2` và KHÔNG reset flipCardIndex sau khi gửi ⇒ t
  - fc — KHÔNG nằm trong 709, nằm trong mô tả người chơi của gói VÀO BÀN / CHIA BÀI array<int>                   [BAT BUOC] (CHAC)  @LiengController.js:532
      nghia : Trạng thái lật đã có sẵn, dùng khi vào bàn giữa ván / reconnect. LiengController.js:531-558: với MỖI người, nếu f.fc không rỗng thì duyệt từng mã v: nếu là TÔI, tra chỉ số b = f.cs.indexOf(v) (nên mô tả của chính tôi phải có CẢ cs lẫn fc, và fc phải là tập con của cs), rồi đẩy lá lên + tắt tương tác
      thieu : Quên fc: người reconnect thấy một bàn KHÔNG AI lật lá nào (sai hoàn toàn thông tin cược), và totalCardShow của chính họ = 0 nên client cho lật thêm 2 lá nữa ⇒ server từ chối ⇒ người chơi tưởng client treo. Nếu fc có mã KHÔNG nằm trong cs của chính mình: dòng 540 `-1 == b` ⇒ continue ⇒ bỏ qua im lặng (may là không crash). Nếu fc gửi quá 2 mã: totalCardShow vượt 2, không có cửa chặn (548-549) — chỉ 

  -- NHIP THOI GIAN --
   * 20 GIÂY mỗi lượt — HARDCODE ở client, gói 701 KHÔNG mang trường thời gian nào: `this.getPlayer(o).startCountDown(20)` tại C:/Reverse/go88/assets/scripts/L00/LiengController.js:881. Chỉ chạy khi tham số thứ 3 n==0 (dòng 880), tức không chạy khi 702 gọ
   * 10 GIÂY sau khi chia bài — cũng hardcode: LiengController.js:702 `s.startCountDown(10)` cho từng người trong nhánh chia bài, và LiengController.js:611 `this._thisPlayerView.startCountDown(10)` cho chính mình.
   * Chống bấm 2 lần 2 GIÂY cho Úp / Theo / Xem: LiengController.js:1189, 1198, 1208 (`(now - oldClickTime)/1000 < 2` thì bỏ qua). Nút Tố chỉ 0,3 GIÂY: LiengController.js:1218.
   * `oldClickTime = 0` được reset ở ĐẦU mỗi changeTurn (LiengController.js:876) ⇒ ngay khi 701 tới, người chơi bấm được liền, hàng rào 2 giây không dính sang lượt mới.
   * Auto-gửi (isCheckCall / isCheckUpXem) KHÔNG đi qua onBtn*Clicked nên KHÔNG bị hàng rào 2 giây chặn — đây là lý do lệnh tự động có thể ra hai lần trong vài mili-giây.
   * Sau 702 FINISH_GAME: 5,5 GIÂY ẩn MoneyUI/ScoreUI (LiengController.js:1033), 6 GIÂY gọi endGame (LiengController.js:1042). Server đừng phát 700 DEAL_CARDS của ván sau sớm hơn ~6 giây, client chưa dọn xong bàn.
   * Reconnect: bong bóng Úp được đặt trễ 0,3 GIÂY bằng scheduleOnce (LiengController.js:471-473).
   * 🔴 HAI CHỖ BACKEND PHẢI CHỊU LỆNH ĐẾN HAI LẦN (cùng một khung 701, cách nhau ~0ms) — điều kiện rẽ nhánh chính xác: cổng ngoài là `tP.uid == tôi` VÀ `n == 0` VÀ gói CÓ fP (LiengController.js:940, nằm trong khối 884). (a) Nếu `maxBet > tableBetUI.money 
   * 🔴 CLIENT TỰ ĐỔI NHÃN: LiengController.js:930-931 — nếu fP.pS == CALL(2) VÀ fP.cb == this.bet (đúng bằng mức cược bàn) thì client vẽ bong bóng CHECK("Xem") thay vì CALL("Theo"), ĐỒNG THỜI nhánh else-if 932 bị bỏ nên chip KHÔNG bay và tableBetUI.money 
  -- CHUA RO --
   ? tP có ô nào khác ngoài uid không? Client Liêng chỉ đọc tP.uid (LiengController.js:879). Đối chiếu cùng họ: PokerController.js:339, 357, 370 cũng chỉ đọc tP.uid. KHÔNG CHỨNG MINH ĐƯỢC server Go88 có gửi thêm ô nào (ví dụ thời gian lượt) — không có bản
   ? fP.cb có bao gồm tiền cược khởi điểm (ante/mù) hay không? Suy ra là CÓ, từ LiengController.js:930 `this.bet == r` — client so cb với MỨC CƯỢC BÀN để quyết định đổi nhãn CALL→CHECK, chỉ hợp lý nếu cb đã tính cả tiền đặt ban đầu. Củng cố thêm bởi dòng 
   ? Khung 701 MỞ VÒNG có thật sự không mang fP không? Client rõ ràng có hai nhánh (LiengController.js:884 vs 954, và 964), và nhánh không-fP làm việc quan trọng là gọi flipAllCard() → bật btnFlipCard (dòng 784) tức mở đường cho cmd 709. Nhưng cũng có đườ
   ? Ngoại lệ ném ra từ changeTurn/onReceiveFlipCards đi đâu? Đã đọc WSHandlerBase.js:440-446 onWsReciveMessage — KHÔNG có try/catch bao quanh switch. Chưa truy tới lớp WebSocketConnecter để xem có bẫy ở tầng dưới không. Kết luận an toàn: coi như ngoại lệ
   ? `this.bet` (mức cược bàn) client lấy từ đâu ở Liêng? Được đặt qua GameController.js:449-455 (setGameConfig) từ cấu hình phòng, không phải từ 701/709. Chưa dò xem gói nào cấp — nằm ngoài nhóm này nhưng cả 930 lẫn 933/935 đều chia cho `1.3 * this.bet`,
   ? `isDisChangeTurn` (LiengController.js:874) được đặt true mỗi lần chuyển lượt và reset ở 380, nhưng tra toàn tệp KHÔNG có chỗ nào ĐỌC nó. Cờ chết trong bản dịch ngược. Không cần backend quan tâm — ghi ra để người sau khỏi đi tìm ý nghĩa.
   ? Trần 2 lá lật mỗi người là luật của Liêng hay chỉ là giới hạn giao diện? Client ép cứng ở hai chỗ (LiengController.js:1169 `totalCardShow < 2` và 1308 `totalCardShow >= 2`), còn CardSet.flipCard lại tự chặn ở lá thứ 3 vì flipIndex bắt đầu từ 1 (CardS

  ##### SOAT LAI #####
  -- O GHI SAI --
   ! cmd 701 . fP.cb — mục (4), công thức số chip bay: Bản hợp đồng ghi "số chip bay = (cb - tableBetUI.money)/(1.3*bet)". SAI: giá trị đó bị VỨT BỎ. Mã thật tại C:\Reverse\go88\assets\scripts\L00\LiengController.js:933-937:

  var f = (r - h.tableBetUI.money) / (1.3 * this.bet);
  if (f > 0) {
    f = r
     DUNG: Số chip bay = cb / (1.3 * this.bet), làm tròn xuống bởi runChipAnimation; nếu ra 0 thì ép = 1. Hệ quả cho backend, quan trọng hơn công thức: toàn bộ setMoney nằm TRONG `if (f > 0)`, mà f ở cổng chặn = (cb - số đang hiển thị)/(1.3*bet). ⇒ Nếu cb GIỮ N
   ! cmd 701 . fP.cb + fP.pS — thiếu hẳn nhánh 930-931 (CALL đúng bằng mức cược bàn): Bản hợp đồng trình bày khối 933-936 như thể chạy cho mọi pS thuộc {2,3,4,5}. SAI. C:\Reverse\go88\assets\scripts\L00\LiengController.js:930-938 là if/else-if:

  930: if (l != CHECK && r > this.maxBet && (this.maxBet = r), l == CALL && this.bet == r)
     DUNG: Bổ sung vào ô fP.cb (và fP.pS): nếu pS=CALL và cb bằng đúng this.bet thì (a) bong bóng ghi "Xem" chứ KHÔNG phải "Theo" (setLiengStatus(3) đè lên setLiengStatus(2) đã gọi ở 895), và (b) tableBetUI.setMoney KHÔNG được gọi — không có chip nào bay, nhãn 
   ! cmd 700 . fc — vị trí gói mang ô này: Bản hợp đồng ghi fc "nằm trong mô tả người chơi của gói VÀO BÀN / CHIA BÀI". Phần "CHIA BÀI" SAI. Tra toàn tệp C:\Reverse\go88\assets\scripts\L00\LiengController.js cho `fc` chỉ ra ĐÚNG 3 dòng: 532, 533, 534 — cả ba nằm trong onJoinRoomPlaying (443-5
     DUNG: fc chỉ được đọc trong onJoinRoomPlaying, tức gói INGAME_JOIN_TABLE_INFOS (Global_Message 202, MessageCardGameHandler.js:237) và đường reconnect onReconnect (LiengController.js:440-442 gọi thẳng onJoinRoomPlaying). Nhét fc vào khung 700 DEAL_CARDS là 
   ! cmd 701 . fP.pS — mục (a), điều kiện ở dòng 890: Bản hợp đồng ghi "890: nếu là TÔI và =1 thì isUpBai=true + ẩn btnFlipCard". Thiếu một vế của điều kiện. Mã thật LiengController.js:890: `if (this._thisPlayerView.isPlaying && this._thisPlayerView.userID == s && l == m.ELiengPlayState.FOLD)`.
     DUNG: Ba vế: _thisPlayerView.isPlaying == true VÀ uid trùng tôi VÀ pS == 1. Nếu client đang là người XEM (isPlaying=false) thì dù server có gửi fP.uid = tôi với pS=1, cờ isUpBai vẫn không bật và btnFlipCard không bị ẩn ở đây. Lưu ý vế này dùng toán tử `==`
   ! cmd 701 . Phần "chưa rõ" — cite `this.bet` lấy từ setGameConfig: Ghi "GameController.js:449-455 (setGameConfig)". Sai số dòng. Trong C:\Reverse\go88\assets\scripts\L00\GameController.js, setGameConfig ở dòng 439, `this.bet = t` ở dòng 440. Dòng 449-455 là hàm KHÁC: setMoneyBuyInThreshold.
     DUNG: GameController.js:439-448 là setGameConfig, gán this.bet = tham số thứ nhất ở dòng 440. Nguồn cấp là GameBaseController.onGetInGameTableInfo (GameBaseController.js:68-80) đọc `e.b` từ khung INGAME_JOIN_TABLE_INFOS (Global_Message 202). Nỗi lo của họ 
  -- O BI SOT (quan trong hon) --
   + cmd 702 . fP.iw, fP.mX, fP.rh, fP.cs (và fP.m, fP.rM bị tiêu thụ lần hai)  @C:\Reverse\go88\assets\scripts\L00\LiengController.js:1093
     Bản hợp đồng khẳng định ở tiêu đề cmd 701: "khung 702 BẮT BUỘC cũng phải mang fP đúng hình dạng của 701". Câu này THIẾU BỐN Ô. Ngoài đường changeTurn(e,i,true), cùng một object fP còn bị đọc lần thứ hai qua runFinishAnimation dòng 1032 `this.updateUs
     thieu: Không khung nào báo lỗi, tất cả hỏng im lặng: (1) thiếu rh ⇒ setScore(undefined, iw) ở 1122 vẽ bảng điểm rỗng/sai cho chính người vừa hành động; (2) thiếu iw ⇒ luôn rơi vào else, phát tiếng THUA (1109) và gọi r.setMoney(m) ngay thay vì trễ 3.7s, không có hiệu ứng runWinAction và không có popup tiền 
   + cmd 701 . tP.uid và fP.uid — ràng buộc "phải là người client ĐÃ BIẾT"  @C:\Reverse\go88\assets\scripts\L00\LiengController.js:881
     Cả hai ô đều đi thẳng vào getPlayer, mà GameController.getPlayer (C:\Reverse\go88\assets\scripts\L00\GameController.js:456-458) chỉ là `return this.AllPlayers[t];` — một phép tra map theo uid, KHÔNG có giá trị mặc định. AllPlayers chỉ được nạp ở Game
     thieu: Nếu 701 mang tP.uid hoặc fP.uid của một người client chưa được báo (vào bàn giữa ván mà server gửi 701 TRƯỚC gói 200/206, hoặc bot sinh ra rồi mới thông báo, hoặc uid lệch hoa-thường/khoảng trắng): `undefined.startCountDown` ném TypeError NGAY. WSHandlerBase.onWsReciveMessage (C:\Reverse\go88\assets
   + cmd 709 . uid — ràng buộc "đúng một lần, chỉ khi tôi vừa xin"  @C:\Reverse\go88\assets\scripts\L00\LiengController.js:1163
     Nhánh CHÍNH MÌNH của onReceiveFlipCards mở bằng dòng 1163 `if (0 == this.listCardScripts[this.flipCardIndex].isSelected)`. Chỉ số flipCardIndex bị đặt về -1 ở HAI chỗ: ngay sau khi xử lý xong một lá (1168) và lúc chia bài (`this.flipCardIndex = -1` t
     thieu: Server phát lại 709 với uid = tôi trong lúc flipCardIndex == -1 (gửi trùng, gửi tự phát không do tôi xin, hoặc phát lại toàn bộ lịch sử lật bài lúc reconnect) ⇒ `Cannot read property 'isSelected' of undefined` ⇒ khung chết. Hậu quả dây chuyền: totalCardShow không tăng, btnFlipCard không bị ẩn ⇒ ngườ
   + cmd 701 . fP.pS — hành vi khi giá trị nằm ngoài 1..5  @C:\Reverse\go88\assets\scripts\L00\PlayerStatusUI.js:64
     Bản hợp đồng khai kiểu "int, ELiengPlayState 1..5" nhưng không nói điều gì xảy ra ngoài dải đó, trong khi chính enum ELiengPlayState (C:\Reverse\go88\assets\scripts\L00\GameDefine.js:154-161) có TURN = 6 và đường vào bàn onJoinRoomPlaying:458-459 DÙN
     thieu: pS = 6 (TURN): 6-1 = 5 >= 5 ⇒ hàm THOÁT IM LẶNG, không có bong bóng nào hiện. Nhưng changeTurn thì vẫn chạy tiếp: 900 `1 !== l` đúng ⇒ currentBet bị gán = cb, 928 không khớp state nào ⇒ chip không bay, 930 không chạm maxBet. Kết quả là currentBet nhảy mà maxBet không nhảy ⇒ 941 tính sai nút Theo/Xem
   + cmd 701 . fP.uid — ràng buộc phụ: người đó phải đã được đánh dấu `pi` trong gói vào bàn/chia bài  @C:\Reverse\go88\assets\scripts\L00\LiengController.js:902
     Toàn bộ khối tính lại ba nút Tố/Theo/Xem (LiengController.js:914-927) nằm trong `if (null != h.tableBetUI)`, với h là PlayerView của NGƯỜI VỪA HÀNH ĐỘNG, không phải của tôi. tableBetUI chỉ được gắn trong setOtherPlayerCards dòng 692 `s.setTableBetUI(
     thieu: Nếu 701 mang fP.uid của một người mà gói 202/700 trước đó không khai `pi` (ví dụ bot vừa ngồi vào giữa ván, hay người xem bị server tính nhầm là đang chơi): vòng đếm 907-913 vẫn chạy, bong bóng vẫn vẽ, nhưng TOÀN BỘ 914-927 bị bỏ qua ⇒ nút Tố không được ẩn dù tôi không đủ chip để tố, người chơi bấm 
  nhan xet: Tôi mở lại từng tệp, từng dòng, và đối chiếu toàn bộ. Kết luận chia làm hai phần rõ rệt.

**Phần các Ô của chính hai khung 701 và 709: họ KHÔNG SÓT ô nào.** Tôi liệt kê đầy đủ mọi phép đọc thuộc tính trên payload:
- `changeTurn` (LiengController.js:869-979) đọc đúng 6 chỗ: `i.tP` (878), `i.tP.uid` (879), `i.fP` (884 và 964), rồi khối phá cấu trúc 885-889 lấy `uid`/`cb`/`m`/`pS`. Không còn gì khác.
- `onReceiveFlipCards` (1158-1178) đọc đúng 2 ô: `t.uid` (1159), `t.cs` (1160), dùng qua `cs.length` (1161) và `cs[0]` (1174). Không còn gì khác.
- Lớp cha không thêm ô nào: `GameBaseController.chang

====================================================================================================
NHOM: chot-van-va-vao-lai
====================================================================================================

### cmd 702  FINISH_GAME — chốt ván, chia tiền
    Server gửi BROADCAST cho cả bàn (mọi người ngồi + người xem) đúng một lần khi ván kết thúc. Client vào LiengController.onReceiveMessage:295 → finishGame(cmd, data):996 → gọi changeTurn(cmd, data, true):1018 (vẽ nốt hành động cuối) → runFinishAnimation:1021. Toàn bộ hoạt cảnh chốt ván dài 6,0 giây do CLIENT tự đếm, server không gửi thêm gì.

  - fP           object                       [BAT BUOC] (CHAC)  @LiengController.js:1007
      nghia : Người chơi hành động CUỐI CÙNG làm ván kết thúc, kèm luôn kết quả chia tiền của chính người đó. Là một ô gốc, KHÔNG nằm trong mảng ps.
      thieu : Dòng 1007 `i.fP.uid` ném TypeError NGAY dòng đầu finishGame ⇒ cả handler chết: không hoạt cảnh, không cập nhật tiền, không gọi endGame ⇒ BÀN TREO VĨNH VIỄN, phải thoát game vào lại. Ngược lại nếu nhét fP vào TRONG ps thì :1024-1032 gọi updateUserFinishGame hai lần cho cùng người ⇒ hai hộp điểm chồng nhau, hai lần tiếng thắng, hai MoneyUI bay lên.
  - fP.uid       string                       [BAT BUOC] (CHAC)  @LiengController.js:886
      nghia : ID người hành động cuối. Client tra `getPlayer(uid)` trong từ điển AllPlayers.
      thieu : getPlayer trả undefined ⇒ dòng 895 `h.setLiengStatus(l)` ném TypeError ⇒ chết handler như trên. Bắt buộc phải là uid ĐANG có trong bàn (đã gửi ở 202/203), không được là người vừa bị đá ra.
  - fP.pS        int (ELiengPlayState 1..6)   [BAT BUOC] (CHAC)  @LiengController.js:889
      nghia : Hành động cuối cùng: 1 FOLD, 2 CALL, 3 CHECK, 4 RAISE, 5 ALL_IN. Quyết định bong bóng trạng thái và việc úp đen bài.
      thieu : PlayerStatusUI.setLiengStatus(undefined): `undefined-1 >= len` = false ⇒ KHÔNG bị chặn, gán label.string = listStringText[NaN] = undefined ⇒ bong bóng hiện chữ rác. Nặng hơn: pS != 1 thì dòng 902 đọc `h.tableBetUI.money` không hề kiểm null — nếu người này chưa từng được cấp tableBetUI (pi=0 lúc chia bài) là ném TypeError, treo bàn.
  - fP.cb        long                         [BAT BUOC] (CHAC)  @LiengController.js:887
      nghia : Tổng tiền cược TÍCH LUỸ của người đó sau hành động cuối (tuyệt đối, không phải phần thêm). Client vẽ chồng chip cuối cùng bay ra bàn bằng hiệu `cb - chip đang hiện`.
      thieu : Dòng 901 `this.currentBet = undefined`; dòng 933 `f = (undefined - money)/(1.3*bet)` = NaN ⇒ `NaN > 0` false ⇒ KHÔNG vẽ chip của cú đặt cuối. Người xem thấy tiền bị trừ mà chip không bao giờ ra bàn, rồi nồi lại gom đủ tiền — lệch hình, không có thông báo lỗi.
  - fP.m         long                         [BAT BUOC] (CHAC)  @LiengController.js:1096
      nghia : CHIP TRÊN BÀN của người đó SAU khi đã chia tiền xong (không phải ví thật). Client gán vào nhãn tiền dưới avatar.
      thieu : updateUserFinishGame:1096 lấy n = undefined rồi setMoney(undefined) ⇒ formatMoneyNumber(undefined) in ra nhãn rác ("NaN"/rỗng). Lưu ý: trong 702 nhánh :905 bị bỏ qua (tham số n=true), nên m CHỈ có tác dụng qua updateUserFinishGame — nếu backend tưởng m ở fP chỉ để changeTurn dùng mà bỏ trống thì vẫn hỏng nhãn tiền.
  - fP.iw        bool                         [BAT BUOC] (CHAC)  @LiengController.js:1095
      nghia : is-win: người này có thắng ván không. Quyết định khung ảnh hộp điểm (_win/_lose), tiếng thắng/thua, hiệu ứng ăn tiền và thời điểm cập nhật nhãn tiền.
      thieu : Thiếu ⇒ coi như THUA: hộp điểm lấy khung "_lose", phát tiếng thua, KHÔNG có MoneyUI bay lên, và nhãn tiền được set NGAY tức thì thay vì chờ 3,7 s. Người thắng thật sẽ thấy mình thua nhưng số dư lại tăng — lỗi nhìn thấy được ngay và rất mất niềm tin.
  - fP.mX        long                         [BAT BUOC] (CHAC)  @LiengController.js:1097
      nghia : Số tiền THẮNG của ván này (phần chênh, hiển thị trên MoneyUI bay lên). Chỉ được đọc khi iw = true.
      thieu : Chỉ hại khi iw=true: MoneyUI.setMoney(undefined):MoneyUI.js:68-69 in ra "NaN" và vì `undefined > 0` false nên lấy khung borderLose ⇒ người thắng thấy số tiền bay lên màu THUA. Khi iw=false thì ô này vô hại (không đọc).
  - fP.rM        long                         [BAT BUOC] (CHAC)  @LiengController.js:1098
      nghia : Ví THẬT ngoài bàn sau khi chốt ván (real money). Client gán thẳng vào PlayerView._realMoney.
      thieu : _realMoney = undefined. Hậu quả không thấy ngay mà nổ ở ván sau: withdrawMoney():332 so `this._thisPlayerView._realMoney < this.minMoneyBuyIn` ⇒ `undefined < x` = false ⇒ client cho mở popup buy-in dù ví rỗng, hoặc ngược lại chặn nhầm. Đây là ô hỏng-im-lặng điển hình.
  - fP.rh        int (0..12)                  [BAT BUOC] (CHAC)  @LiengController.js:1099
      nghia : Mã loại bài để vẽ hộp điểm: 0..9 = điểm nút, 10 = Ảnh, 11 = Liêng, 12 = Sáp.
      thieu : LiengScoreUI.setScore:66-86: undefined không lọt nhánh `<10` cũng không khớp 10/11/12 ⇒ n = "" ⇒ getSpriteFrame("_lose") trả null ⇒ hộp điểm hiện ra NHƯNG TRỐNG TRƠN, không chữ không ảnh. Riêng rh = null thì `null < 10` đúng ⇒ in chữ "null" ngay trên mặt bàn.
  - fP.cs        int[3]                       [BAT BUOC] (CHAC)  @LiengController.js:1102
      nghia : Ba lá bài (ordinal) của người đó, để lật ngửa lúc chốt ván. Chỉ đọc khi uid KHÁC người đang ngồi máy.
      thieu : showCardPlayer:983 có chốt chặn `null != e` nên KHÔNG chết, nhưng bài của người đó ở nguyên mặt úp trong suốt 6 giây chốt ván rồi biến mất ⇒ không ai kiểm chứng được kết quả. Với chính mình thì không cần (bài đã nằm trên tay).
  - fP.dn        string                       [tuy chon] (CHAC)  @LiengController.js:1013
      nghia : Tên hiển thị. Bị đọc rồi vứt (toán tử phẩy), tàn dư mã gốc.
      thieu : Không sao. Dòng 1013 chỉ là biểu thức rỗng, không gán đi đâu.
  - fP.u         string                       [tuy chon] (CHAC)  @LiengController.js:1095
      nghia : Tên tài khoản. Bị đọc rồi vứt trong updateUserFinishGame.
      thieu : Không sao — `(t.u, t.iw)` chỉ lấy giá trị vế phải.
  - ps           array<object>                [BAT BUOC] (CHAC)  @LiengController.js:1024
      nghia : Kết quả chia tiền của TẤT CẢ người chơi còn lại trong ván (trừ fP). Bao gồm cả người đã bỏ bài và người thua.
      thieu : Dòng 1024 `e.ps.length` ném TypeError ⇒ chết handler giữa chừng: hộp điểm/tiền của nồi đã vẽ nhưng không bao giờ gọi endGame ⇒ bàn treo. Nếu gửi mảng rỗng thì chỉ mình fP được cập nhật, tất cả người khác giữ nguyên số tiền cũ trên màn hình cho tới ván sau.
  - ps[].uid     string                       [BAT BUOC] (CHAC)  @LiengController.js:1094
      nghia : ID người chơi.
      thieu : getPlayer(undefined) trả undefined ⇒ dòng 1112 `r._realMoney = a` ném TypeError ⇒ chết handler ⇒ treo bàn.
  - ps[].iw      bool                         [BAT BUOC] (CHAC)  @LiengController.js:1095
      nghia : Người này có thắng không. Ở Liêng có nồi phụ nên CÓ THỂ nhiều người cùng iw = true.
      thieu : Như fP.iw: người thắng nồi phụ bị vẽ khung thua, không có tiền bay lên, nhãn tiền nhảy tức thì thay vì chờ 3,7 s.
  - ps[].m       long                         [BAT BUOC] (CHAC)  @LiengController.js:1096
      nghia : Chip trên bàn của người đó SAU khi chốt ván.
      thieu : Nhãn tiền dưới avatar in giá trị rác. Đây là ô BẮT BUỘC CẢ CHO NGƯỜI THUA — nhánh else dòng 1140 vẫn gọi setMoney(n) cho người thua, nên bỏ m ở người thua là nhãn tiền của họ hỏng.
  - ps[].mX      long                         [tuy chon] (CHAC)  @LiengController.js:1097
      nghia : Số tiền thắng của ván, chỉ đọc khi iw = true.
      thieu : Bắt buộc khi iw = true (MoneyUI in "NaN" + khung thua). Khi iw = false thì không đọc, bỏ được.
  - ps[].rM      long                         [BAT BUOC] (CHAC)  @LiengController.js:1098
      nghia : Ví thật ngoài bàn sau khi chốt ván.
      thieu : Bắt buộc CẢ CHO NGƯỜI THUA — dòng 1112 chạy trước mọi rẽ nhánh. Thiếu ⇒ _realMoney = undefined ⇒ chốt chặn buy-in ở ván sau sai (xem fP.rM).
  - ps[].rh      int (0..12)                  [BAT BUOC] (CHAC)  @LiengController.js:1099
      nghia : Mã loại bài, vẽ hộp điểm.
      thieu : Bắt buộc CẢ CHO NGƯỜI THUA — hộp điểm được dựng cho mọi phần tử ps trước khi rẽ nhánh thắng/thua (dòng 1114-1122). Thiếu ⇒ hộp điểm trống trơn treo trên đầu người thua suốt 5,5 s.
  - ps[].cs      int[3]                       [BAT BUOC] (CHAC)  @LiengController.js:1102
      nghia : Ba lá bài của người đó để lật ngửa. Chỉ đọc khi uid khác mình.
      thieu : Không chết nhưng bài người đó không bao giờ ngửa ⇒ người chơi không kiểm chứng được ai thắng vì sao. Cần quyết định nghiệp vụ: có ngửa bài người ĐÃ BỎ (pS=1) hay không — client ngửa bất cứ ai có cs.
  - ps[].u       string                       [tuy chon] (CHAC)  @LiengController.js:1095
      nghia : Tên tài khoản, đọc rồi vứt.
      thieu : Không sao.
  - pots         array<object>                [BAT BUOC] (CHAC)  @LiengController.js:1022
      nghia : Danh sách NỒI (nồi chính + các nồi phụ). Client dựng mỗi nồi một TableBetUI rải NGANG giữa bàn, cách nhau 170 px, tâm là giữa mảng: x = 170*(index - pots.length/2).
      thieu : updatePotFinishGame:1047 có chốt `void 0 != t` nên KHÔNG chết, nhưng hoàn toàn không có nồi nào được dựng ⇒ chip đã đặt của mọi người NẰM LẠI trước mặt họ, không bay đi đâu, rồi bị reset() xoá sạch lúc 6,0 s. Tiền vẫn đúng nhưng hình thì người chơi thấy tiền bốc hơi.
  - pots[].m     long                         [BAT BUOC] (CHAC)  @LiengController.js:1051
      nghia : Tổng tiền của nồi đó. Hiện trên nhãn giữa nồi ở giây thứ 2.
      thieu : setMoney(undefined, false):TableBetUI.js:137 in nhãn rác ngay giữa bàn. Không chết.
  - pots[].uid   string                       [BAT BUOC] (CHAC)  @LiengController.js:1052
      nghia : Người ĂN nồi này. Client dùng để tính toạ độ đích cho chồng chip bay về (moveChipToPlayer).
      thieu : Dòng 1067-1068 `getPlayer(uid)` trả undefined ⇒ `c.tableBetUI` ném TypeError NGAY TRONG vòng lặp nồi ⇒ chết cả handler 702 ⇒ TREO BÀN. Đây là ô nguy hiểm nhất của nhóm pots: bắt buộc là uid đang ngồi trong bàn, không được là người đã rời bàn giữa ván.
  - pots[].dn    string                       [tuy chon] (CHAC)  @LiengController.js:1053
      nghia : Tên người ăn nồi — đọc rồi vứt.
      thieu : Không sao.
  - pots[].id    int                          [tuy chon] (SUY_LUAN)  @LiengController.js:1053
      nghia : Số hiệu nồi (suy đoán: 0 = nồi chính, tăng dần cho nồi phụ) — đọc rồi vứt.
      thieu : Không sao. Thứ tự vẽ lấy theo INDEX trong mảng chứ không theo id, nên backend phải xếp mảng pots theo đúng thứ tự muốn hiển thị.
  - mX           long                         [tuy chon] (CHAC)  @LiengController.js:1011
      nghia : Ô mX ở GỐC gói (ngang hàng fP/ps/pots) — đọc rồi vứt ở dòng 1011. Khác hoàn toàn với fP.mX và ps[].mX.
      thieu : Không sao. Đừng nhầm: tiền thắng hiển thị lấy từ mX BÊN TRONG mỗi người, không phải mX gốc.
  - tP           object {uid}                 [tuy chon] (CHAC)  @LiengController.js:878
      nghia : Người tới lượt — ô này BẮT BUỘC ở 701 nhưng ở 702 thì vô nghĩa.
      thieu : Không sao: changeTurn được gọi với cờ n=true nên nhánh `if (0 == n)` ở dòng 880 và 959 đều bị bỏ qua, tP chỉ được gán vào biến cục bộ rồi không dùng. Gửi thừa cũng không hại.


### cmd 202  INGAME_JOIN_TABLE_INFOS — ảnh chụp bàn cho người vào giữa ván
    Server gửi RIÊNG cho một người, ngay sau khi người đó vào bàn (vào mới, xem bàn, hoặc mất kết nối rồi vào lại). Đường đi thật: GameController.onReceiveMessage:284 → onGetInGameTableInfo → GameBaseController.onGetInGameTableInfo:69 (đọc phần gốc + dựng danh sách người chơi qua addPlayerWithDict) → rẽ nhánh theo cờ `re` sang LiengController.onReconnect:440 hoặc onJoinRoomPlaying:443 (dựng lại bài, c

  - cmd          int                          [BAT BUOC] (CHAC)  @LiengController.js:441
      nghia : Mã lệnh 202, nằm trong chính thân gói. onReconnect:441 lấy lại `t.cmd` để chuyển tiếp.
      thieu : onJoinRoomPlaying nhận cmd = undefined. Ở Liêng tham số này không được dùng tiếp nên chưa gây hại, nhưng phá vỡ giả định của lớp gốc — không có lý do gì để bỏ.
  - gS           int                          [BAT BUOC] (CHAC)  @GameBaseController.js:72
      nghia : Trạng thái ván ở phía server. 4 = ĐANG CHƠI (client chuyển sang chế độ xem/vào lại); 5 = ĐANG CHỐT VÁN/trả thưởng (client cố tình KHÔNG dựng bài, không dựng chip, ẩn nút Sẵn sàng và chờ ván mới).
      thieu : Thiếu ⇒ state giữ nguyên WAITING ⇒ client tưởng bàn đang chờ: gọi startBetting(rmT) chạy thanh đếm giờ vào ván, KHÔNG chạy nhánh vào lại ⇒ người vào lại giữa ván mất sạch bài và nút bấm, ngồi nhìn tới khi hết giờ và bị bỏ bài tự động. Gửi 5 nhầm thành 4 (hoặc ngược lại) thì bài của cả bàn không được dựng.
  - re           bool                         [BAT BUOC] (CHAC)  @GameBaseController.js:112
      nghia : Cờ VÀO LẠI: true = người này đang có ghế trong ván đang chạy (reconnect); false/thiếu = người xem thật sự. Chỉ được đọc khi gS = 4.
      thieu : 🔴 Ô đắt nhất của gói 202. Thiếu hoặc false ⇒ isReconnect = false ⇒ client bật popup "bạn đang xem bàn" và BỎ QUA toàn bộ khối :477-491: listBtnMain không bao giờ bật, btnFlipCard tắt, state không thành PLAYING ⇒ người chơi có tiền trong nồi MÀ KHÔNG BẤM ĐƯỢC GÌ, đứng nhìn hết 20 giây rồi bị bỏ bài. Không có một dòng báo lỗi nào.
  - rmT          long (MILI GIÂY)             [BAT BUOC] (CHAC)  @LiengController.js:460
      nghia : Thời gian CÒN LẠI của lượt hiện tại. Đây là ĐỒNG HỒ DUY NHẤT do server điều khiển trong gói này — client chia 1e3 rồi chạy đồng hồ vòng cung cho người đang tới lượt.
      thieu : startCountDown(NaN):PlayerView.js:413-432 ⇒ `timeScale = animationEnd/NaN` = NaN ⇒ vòng cung đếm ngược ĐỨNG IM hoặc biến mất. Người vào lại không biết còn bao lâu, tưởng còn nhiều giờ rồi bị bỏ bài. Gửi nhầm đơn vị GIÂY (ví dụ 15 thay vì 15000) ⇒ đồng hồ chạy hết trong 0,015 s, nháy một cái rồi tắt.
  - b            long                         [BAT BUOC] (CHAC)  @GameBaseController.js:71
      nghia : Mức cược gốc của bàn (bet). Dùng ở 3 chỗ: cấu hình bàn, giá trị bù khi ps[].cb vắng mặt, và mẫu số tính số chip cần vẽ.
      thieu : Thiếu/0 ⇒ setOtherPlayerCards:695-696 lấy `this.bet` = undefined để bù cược ⇒ nhãn tiền hỏng; và ở 701/702 dòng 933 chia cho `1.3*0` = Infinity ⇒ số chip vẽ bị cắt về maxChip (không chết, nhưng chồng chip luôn sai).
  - Mu           int                          [BAT BUOC] (CHAC)  @GameBaseController.js:76
      nghia : Số ghế tối đa của bàn. Riêng Liêng: 9 thì hiện đủ 9 nút mời, 5 thì chỉ hiện 5 vị trí trong mảng POS5.
      thieu : showHideInviteBtn:142-150 — `9 === undefined` false và `5 === undefined` false ⇒ TẤT CẢ nút mời bị tắt ⇒ không ai mời được người vào bàn. Im lặng hoàn toàn.
  - mMBI         long                         [BAT BUOC] (CHAC)  @GameBaseController.js:90
      nghia : Số tiền buy-in TỐI THIỂU. Client lưu vào minMoneyBuyIn và GamePlayManager.minBuyIn.
      thieu : withdrawMoney:332 so `_realMoney < undefined` = false ⇒ client LUÔN cho mở popup buy-in kể cả ví rỗng, rồi server mới từ chối ⇒ người chơi ăn popup lỗi thay vì lời nhắc "Bạn không đủ tiền để buy-in". Popup chọn mức buy-in cũng dựng thang từ min/max nên min = undefined là thang trống.
  - MMBI         long                         [BAT BUOC] (CHAC)  @GameBaseController.js:89
      nghia : Số tiền buy-in TỐI ĐA. Lưu vào maxMoneyBuyIn và GamePlayManager.maxBuyIn, là đầu vào của showPopupBuyIn.
      thieu : showPopupBuyIn(undefined, min, bet):338 ⇒ thanh kéo chọn tiền không có trần ⇒ bảng chọn buy-in dựng hỏng hoặc rỗng, người chơi không mua được chip vào bàn.
  - ps           array<object>                [BAT BUOC] (CHAC)  @GameBaseController.js:92
      nghia : Toàn bộ người ĐANG Ở TRONG BÀN (cả người chơi lẫn người xem, kể cả chính mình). Client duyệt 2 lượt: createListPlayerWhenGetTableInfo dựng avatar/ghế, rồi LiengController:455-502 dựng bài/chip/đồng hồ.
      thieu : createListPlayerWhenGetTableInfo:501 `t.length` ném TypeError ⇒ vào bàn là màn hình trắng. Bắt buộc phải CHỨA CHÍNH MÌNH, nếu thiếu thì _thisPlayerView không được tạo và mọi truy cập sau đó ném lỗi.
  - ps[].uid     string                       [BAT BUOC] (CHAC)  @GameController.js:466
      nghia : ID người chơi, là KHOÁ của từ điển AllPlayers mà mọi lệnh sau (701/702/709) tra cứu.
      thieu : localeCompare trên undefined ném TypeError ở :468 ⇒ chết ngay lúc dựng bàn. Sai uid (ví dụ gửi số thay vì chuỗi) thì mọi lệnh sau tra không ra người ⇒ treo bàn ở 702.
  - ps[].pi      bool                         [BAT BUOC] (CHAC)  @LiengController.js:458
      nghia : is-playing: người này CÓ đang trong ván hay chỉ ngồi xem. Quyết định có dựng bộ bài úp, có cấp TableBetUI (ô chứa chip), và có được tính vào playersPlaying (danh sách gom chip về nồi ở 702).
      thieu : Thiếu ⇒ coi như ĐANG XEM: setOtherPlayerCards:687 bỏ qua ⇒ người đó không có bài úp, không có ô chip, và không nằm trong playersPlaying ⇒ đến 702 chip của họ KHÔNG bay về nồi, và nếu fP/pots trỏ tới họ thì `h.tableBetUI.money` ném TypeError ⇒ treo bàn. Ô nhỏ nhưng dẫn tới sập ở lệnh khác.
  - ps[].pS      int (0..6)                   [BAT BUOC] (CHAC)  @LiengController.js:458
      nghia : Trạng thái hiện tại trong ván: 0 = chưa hành động, 1 FOLD, 2 CALL, 3 CHECK, 4 RAISE, 5 ALL_IN, 6 TURN (đang tới lượt). Ba tác dụng: (a) ai có đồng hồ chạy, (b) ai bị úp đen bài + hiện bong bóng "Bỏ", (c) VỚI CHÍNH MÌNH: quyết định hàng nút nào hiện ra.
      thieu : 🔴 Với CHÍNH MÌNH mà pS sai là hỏng chơi: :478-490 rẽ theo `_thisPlayerView.state` — đúng TURN mới bật hàng nút hành động (listBtnMain); gửi 0 hay thiếu thì rơi vào default ⇒ chỉ hiện hàng nút phụ (listBtnTool) ⇒ đang tới lượt mà KHÔNG CÓ NÚT ĐỂ ĐI. Với người khác: thiếu ⇒ không ai có đồng hồ, người đã bỏ bài vẫn hiện bài sáng như đang chơi. Lưu ý pS = 0 KHÔNG nằm trong enum ELiengPlayState nhưng c
  - ps[].cb      long                         [BAT BUOC] (CHAC)  @LiengController.js:461
      nghia : Tiền cược TÍCH LUỸ của người đó trong ván hiện tại (tuyệt đối). Client dùng để đặt lại số chip trước mặt từng người, và để so xem người tới lượt có đang thiếu tiền theo hay không.
      thieu : 🔴 Hai lỗi cùng lúc, đều im lặng. (1) setOtherPlayerCards:694-696: `void 0 == o.cb` ⇒ client TỰ BỊA là người đó đã đặt đúng `b` rồi TRỪ THÊM b lần nữa vào nhãn tiền ⇒ tiền hiển thị của cả bàn bị trừ sai. (2) :461-466: vòng so `c[o].cb > n` không chạy ⇒ người vào lại đang tới lượt mà đang NỢ tiền vẫn thấy nút "Xem" (check) thay vì "Theo" (call) ⇒ bấm xong bị server từ chối, và nếu bật tự động thì gử
  - ps[].cs      int[] (3 lá, hoặc [] )       [BAT BUOC] (CHAC)  @LiengController.js:492
      nghia : Ba lá bài. CHỈ gửi cho phần tử của CHÍNH người nhận gói — client chỉ đọc cs ở nhánh uid trùng với mình, rồi dựng 3 lá trên tay.
      thieu : 🔴 Dòng 492 `e.cs.length` KHÔNG có chốt chặn ⇒ thiếu là ném TypeError giữa vòng lặp ⇒ bàn dựng dở dang, người chơi ngồi trước màn hình hỏng. Cạm bẫy: khối này chạy cho MỌI phần tử trùng uid của tôi, kể cả khi tôi chỉ là NGƯỜI XEM (pi = 0) — nên với người xem vẫn phải gửi mảng RỖNG `[]`, không được bỏ ô. Ngược lại, gửi cs của NGƯỜI KHÁC là lộ bài (client có sẵn hàm dựng, chỉ cần một dòng chỉnh là nh
  - ps[].m       long                         [BAT BUOC] (CHAC)  @GameController.js:471
      nghia : Chip TRÊN BÀN của người đó tại thời điểm chụp ảnh (ví bàn, không phải ví thật). Vào thẳng nhãn tiền dưới avatar.
      thieu : PlayerView.addInfo:326/330 formatMoneyNumber(undefined) ⇒ nhãn tiền của cả bàn in rác ngay khi vào. Ngoài ra _money = undefined làm hỏng phép so ở changeTurn:915 (`currentBet - playerBetBefore >= undefined` = false) ⇒ nút Tố/Theo hiện sai ở lượt sau.
  - ps[].As      object {vip, gold, chip, safe} [BAT BUOC] (CHAC)  @GameController.js:487
      nghia : Túi tài sản ngoài bàn của người chơi. Client gắn thêm rM vào chính object này rồi đọc lại trong PlayerView.addInfo.
      thieu : 🔴 BẮT BUỘC LÀ MỘT OBJECT, kể cả rỗng `{}`. Thiếu ⇒ hai chỗ ném TypeError: GameController.js:492 `p.rM = m` (gán thuộc tính lên undefined) và PlayerView.js:345 `void 0 != d.rM` (đọc trên undefined) ⇒ VÀO BÀN LÀ SẬP, không dựng nổi một avatar nào. Đây là ô dễ quên nhất vì client không dùng nội dung của nó ở Liêng, chỉ dùng cái vỏ.
  - ps[].rM      long                         [BAT BUOC] (CHAC)  @GameController.js:490
      nghia : Ví THẬT ngoài bàn. Client chép vào As.rM rồi vào PlayerView._realMoney.
      thieu : PlayerView.js:345-346 là chỗ DUY NHẤT ngoài 702 đặt _realMoney. Thiếu ⇒ _realMoney = undefined cho tới hết ván ⇒ chốt chặn buy-in ở :332 so sánh với undefined nên luôn cho qua ⇒ người hết tiền vẫn mở được popup mua chip, server phải là nơi chặn.
  - ps[].sit     int                          [BAT BUOC] (CHAC)  @GameController.js:474
      nghia : Số ghế người đó ngồi. Client sắp xếp vòng bàn theo ô này (sortVectorPlayers) rồi quy ra indexPos để đặt vị trí bong bóng trạng thái, hướng lật bài, chỗ đặt chip.
      thieu : Sắp xếp hỏng ⇒ nhiều người chồng lên một vị trí hoặc văng ra ngoài màn hình; setLiengStatus:838 rẽ theo indexPos < 5 nên bong bóng "Bỏ" sẽ đặt lệch hẳn sang bên kia. Không có lỗi báo ra.
  - ps[].dn      string                       [BAT BUOC] (CHAC)  @GameController.js:475
      nghia : Tên hiển thị của người khác (với chính mình client lấy từ GamePlayManager.displayName, bỏ qua ô này).
      thieu : PlayerView.addInfo:329 gán thẳng vào lbName.string ⇒ nhãn tên hiện "undefined" dưới mọi avatar người khác.
  - ps[].C       bool                         [BAT BUOC] (CHAC)  @GameController.js:467
      nghia : is-chủ bàn (host). Bật biểu tượng vương miện; với chính mình còn quyết định quyền bấm Bắt đầu và việc ẩn nút Sẵn sàng.
      thieu : Không ai là chủ bàn ⇒ nút Bắt đầu không bao giờ hiện với người đáng ra là chủ ⇒ ván mới không mở được nếu luật bàn cần chủ bấm. Đồng thời onJoinRoomPlaying của lớp gốc:158-166 rẽ theo isHost để bật nút Sẵn sàng, nên người chơi thấy nút sai.
  - ps[].r       bool                         [tuy chon] (CHAC)  @GameController.js:476
      nghia : Đã bấm Sẵn sàng chưa (lưu vào PlayerView.isReady).
      thieu : Chỉ ảnh hưởng biểu tượng Sẵn sàng lúc bàn đang CHỜ. Với ảnh chụp giữa ván (gS = 4/5) thì trạng thái này bị ghi đè khi ván kết thúc, nên bỏ tạm được — nhưng nên gửi cho đúng.
  - ps[].fc      int[] (0..2 phần tử)         [tuy chon] (CHAC)  @LiengController.js:532
      nghia : Những lá người đó ĐÃ LẬT NGỬA công khai (flip card, lệnh 709). Với CHÍNH MÌNH client tìm vị trí lá trong mảng cs rồi đánh dấu; với người khác client gọi CardSet.flipCard lần lượt.
      thieu : Bắt buộc với người ĐÃ lật, bỏ được với người chưa lật (có chốt `void 0 != f.fc` ở :532). Thiếu ⇒ bài đã công khai bị úp lại sau khi vào lại ⇒ người chơi mất thông tin đã mua bằng tiền, và nút Lật bài của chính mình vẫn sáng dù đã lật đủ 2 lá (totalCardShow không tăng ⇒ có thể lật quá số lần cho phép). CẠM BẪY: CardSet.flipCard:561 lật theo BỘ ĐẾM VỊ TRÍ chứ không theo lá, nên thứ tự phần tử trong 
  - ps[].a       string                       [tuy chon] (CHAC)  @GameController.js:488
      nghia : Mã/URL avatar của người khác.
      thieu : Có đường lui: rỗng thì thành "Avatar0", chuỗi lạ thì bốc ngẫu nhiên "Avatar" + số 0..58. Ảnh sai người, không chết.
  - ps[].id      int                          [tuy chon] (CHAC)  @GameController.js:490
      nghia : Một mã số của người chơi, được truyền qua 2 tầng rồi KHÔNG dùng: addInfo nhận vào tham số thứ 10 mà thân hàm không đụng tới.
      thieu : Không sao. Có chốt mặc định 0 ở :490.
  - ps[].pid     int|string                   [tuy chon] (CHAC)  @GameController.js:477
      nghia : Cũng được truyền vào addInfo (tham số thứ 9) rồi bỏ không dùng.
      thieu : Không sao.
  - hpwd         bool                         [tuy chon] (CHAC)  @GameBaseController.js:78
      nghia : Bàn CÓ mật khẩu. true thì tắt chế độ ẩn danh (isGameAnDanh = false) và truyền xuống cardGameTableController.setGameConfig.
      thieu : Có chốt null/undefined ở :78. Thiếu ⇒ coi như bàn không mật khẩu ⇒ nếu bàn thật sự có mật khẩu thì tên người chơi vẫn bị ẩn danh sai, và biểu tượng ổ khoá không hiện.
  - aid          int                          [tuy chon] (SUY_LUAN)  @GameBaseController.js:75
      nghia : assetID — loại tiền/tài sản của bàn, chỉ lưu vào this.assetID.
      thieu : Ở Liêng không thấy đọc lại assetID trong luồng nào, nên thiếu chưa gây hại quan sát được. Vẫn nên gửi cho đúng khung chung.
  - tfeg         long (mili giây)             [tuy chon] (CHAC)  @GameBaseController.js:105
      nghia : Thời lượng pha kết thúc ván, chia 1e3 thành timeToFinish.
      thieu : Không sao VỚI LIÊNG: đã tìm khắp mã, timeToFinish chỉ được Catte/Poker/SamLoc/TLDL/BauCua dùng, LiengController không đọc lấy một lần — Liêng chôn cứng 5,5 s và 6,0 s. Có chốt mặc định 5 ở :108.
  - cH           array                        [tuy chon] (CHAC)  @GameController.js:414
      nghia : Lịch sử chat trong bàn, nạp vào khung chat.
      thieu : Có chốt else ⇒ danh sách rỗng, khung chat trắng. Không ảnh hưởng ván bài.

  -- NHIP THOI GIAN --
   * 702 · t=0 s — chip đang đặt trước mặt mọi người bắt đầu bay về các nồi, ease 1,5 s. TableBetUI.moveChips: C:/Reverse/go88/assets/scripts/L00/TableBetUI.js:210 (gọi từ LiengController.js:1069 và :1087)
   * 702 · t=0 s — hộp điểm (LiengScoreUI) hiện cho TẤT CẢ phần tử ps rồi tới fP; người THUA được cập nhật nhãn tiền ngay lập tức. C:/Reverse/go88/assets/scripts/L00/LiengController.js:1114-1122 và :1140
   * 702 · t=0 s — 3 lá bài của chính mình trượt về giữa trong 0,2 s; bài người khác trượt ngửa trong 0,15 s. C:/Reverse/go88/assets/scripts/L00/LiengController.js:1030 và :989
   * 702 · t=2,0 s — mỗi nồi hiện số tiền (pots[].m) rồi xếp chồng chip. C:/Reverse/go88/assets/scripts/L00/LiengController.js:1072-1074
   * 702 · t=2,0 s + thời gian xếp chồng + 0,5 s — chồng chip của nồi bay về phía người ăn nồi (pots[].uid), mỗi chip 0,3 s. C:/Reverse/go88/assets/scripts/L00/LiengController.js:1075-1076 → TableBetUI.js:280
   * 702 · t=3,7 s — NGƯỜI THẮNG mới được cập nhật nhãn tiền (fP.m / ps[].m), lệch 3,7 s so với người thua. C:/Reverse/go88/assets/scripts/L00/LiengController.js:1123-1125
   * 702 · t=0 s, kéo dài 5 s — hiệu ứng hào quang người thắng runWinAction(5). C:/Reverse/go88/assets/scripts/L00/LiengController.js:1126
   * 702 · t=5,5 s — ẩn toàn bộ MoneyUI (số tiền bay lên) và hộp điểm. C:/Reverse/go88/assets/scripts/L00/LiengController.js:1033-1041
   * 702 · t=6,0 s — gọi endGame(): reset bàn, xoá bài, bật lại nút Sẵn sàng / tự động sẵn sàng. 🔴 ĐỪNG gửi DEAL_CARDS mới sớm hơn mốc này, ván mới sẽ bị reset() của ván cũ xoá mất. C:/Reverse/go88/assets/scripts/L00/LiengController.js:1042-1044 và :1143-
   * 202 · t=0,3 s — bong bóng trạng thái của người đã BỎ BÀI (pS=1) mới hiện ra, cố ý trễ. C:/Reverse/go88/assets/scripts/L00/LiengController.js:471-473
   * 202 · đồng hồ của người đang tới lượt chạy đúng rmT/1000 giây — mốc DUY NHẤT trong gói 202 do server quyết. C:/Reverse/go88/assets/scripts/L00/LiengController.js:460
   * 202 · nếu vào lại đúng lúc vừa chia bài chưa ai đi (tất cả ps[].pS = 0), client cho TẤT CẢ cùng chạy đồng hồ rmT/1000 và tắt cả hai hàng nút. C:/Reverse/go88/assets/scripts/L00/LiengController.js:503-510
   * 202 · gS = 5 (đang chốt ván): client bỏ qua hoàn toàn việc dựng bài và dựng chip, chỉ ẩn nút Sẵn sàng rồi chờ — người vào lại thấy bàn TRỐNG cho tới ván sau. C:/Reverse/go88/assets/scripts/L00/LiengController.js:517 và :559-561
  -- CHUA RO --
   ? fP có được PHÉP xuất hiện thêm trong ps không? Mã client bắt buộc fP nằm ở gốc (:1007), còn chuyện trùng lặp thì chỉ suy ra được hậu quả (hai hộp điểm, hai tiếng thắng, hai MoneyUI vì :1024-1032 gọi updateUserFinishGame hai lần). Cần bắt gói live một
   ? Ô mX ở GỐC gói 702 (:1011) bị đọc rồi vứt. Không đoán được nó là tổng nồi, tiền thắng của fP, hay tàn dư. Backend nên gửi gì? Đề xuất: gửi bằng fP.mX cho an toàn, nhưng cần xác nhận.
   ? pots[].id và pots[].dn (:1053) cũng bị đọc rồi vứt. Suy đoán id = số hiệu nồi (0 = nồi chính), dn = tên người ăn nồi. Chưa có bằng chứng. Lưu ý thứ tự VẼ lấy theo index mảng, không theo id.
   ? Người ĐÃ BỎ BÀI thì ở 702 server gửi rh và cs như thế nào? Client ngửa bài (:1102) và vẽ hộp điểm (:1122) cho MỌI phần tử ps, không phân biệt đã bỏ hay chưa. Nếu Go88 thật không lật bài người bỏ thì server phải bỏ trống cs cho họ — nhưng rh thì vẫn c
   ? Tập giá trị đầy đủ của gS. Mã chỉ dùng 4 (đang chơi) và 5 (đang chốt ván). Giá trị lúc bàn đang CHỜ là bao nhiêu (0?) chưa tìm được chỗ khẳng định — mới chỉ suy từ việc `4 === n` là false thì state giữ WAITING.
   ? pS = 0 KHÔNG nằm trong enum ELiengPlayState (enum bắt đầu từ 1) nhưng client đếm riêng `0 == e.pS` ở :458 để nhận ra pha vừa chia bài. Nghĩa chính xác của 0 ("chưa hành động" hay "không tham gia ván") cần xác nhận, vì nó đổi cả việc có chạy đồng hồ c
   ? Với NGƯỜI XEM thuần tuý (pi = 0), server có gửi ps[].cs = [] cho chính người đó không? Mã :492 đọc cs không hề kiểm null cho mọi phần tử trùng uid của mình, kể cả khi đang xem. Nếu Go88 thật bỏ ô này thì client gốc cũng sập — nghĩa là gần như chắc ch
   ? Người vào lại đúng pha gS = 5 sẽ KHÔNG thấy gì (không bài, không chip, không kết quả) cho tới ván sau. Đây là hành vi gốc của Go88 hay là lỗi của bản dịch ngược? Nếu backend muốn cho họ xem kết quả thì phải gửi thêm 702 sau 202 — cần chốt nghiệp vụ.
   ? Thứ tự gửi khi một người vào lại đúng lúc chốt ván: 202 (gS=5) rồi có gửi tiếp 702 cho riêng người đó không? Mã client không cấm, nhưng 702 sẽ ném lỗi nếu người đó chưa có đủ dữ liệu người chơi/tableBetUI trong bàn. Cần thử nghiệm.

  ##### SOAT LAI #####
  -- O GHI SAI --
   ! cmd 202 . Đường định tuyến của gói (phần mở đầu mục 202): Bản hợp đồng ghi đường đi là "GameController.onReceiveMessage:284 → onGetInGameTableInfo → GameBaseController.onGetInGameTableInfo:69". Thiếu mất một tầng: LiengController CÓ ghi đè onGetInGameTableInfo ở C:/Reverse/go88/assets/scripts/L00/LiengContr
     DUNG: Đường đi thật: WSCardGameHandle.js:393 (lấy cmd trong thân gói) → MainGameViewModel.js:135 → LiengController.onReceiveMessage:279 → GameBaseController.onReceiveMessage:134 → GameController.onReceiveMessage:284 → this.onGetInGameTableInfo(i) phân giải
   ! cmd 702 . fP.rM và ps[].rM: Hợp đồng ghi rM chỉ là "Ví THẬT ngoài bàn sau khi chốt ván. Client gán thẳng vào PlayerView._realMoney" — đúng nhưng bỏ mất hậu quả nặng nhất. 6,0 giây sau 702, runFinishAnimation:1042 gọi endGame → LiengController.js:1145 handlePendingPlayers → :136
     DUNG: rM ở 702 phải là số dư ví thật NGOÀI bàn sau khi chốt ván, luôn gửi, luôn là số. Nó vừa nuôi PlayerView._realMoney (:1112) vừa là ngưỡng tự rời bàn ở LiengController.js:1365-1368 (so với `b` của bàn) và ngưỡng chặn mua chip ở :332 (so với mMBI). Gửi 
   ! cmd 702 . fP.m và ps[].m: Hợp đồng chỉ ghi "Client gán vào nhãn tiền dưới avatar" (:1096). Bỏ sót tác dụng thứ hai, chạy ở giây thứ 6: LiengController.js:1394-1395 — `this._thisPlayerView._money < this.bet && this.withdrawMoney()`. withdrawMoney (:330-346) hoặc tự gửi 699 mua
     DUNG: m = chip TRÊN BÀN sau khi chia tiền. Ngoài nhãn tiền, nó còn được so với `b` ở LiengController.js:1394 để quyết định có tự mua chip / bật popup buy-in hay không. Backend phải gửi số chip đã trừ/cộng xong, không phải số trước khi chốt.
   ! cmd 202 . rmT: Ba chỗ sai trong một dòng mô tả. (1) "ĐỒNG HỒ DUY NHẤT do server điều khiển trong gói này" — sai, tfeg trong cùng gói cũng là thời lượng do server đặt (GameBaseController.js:86-88). (2) "chạy đồng hồ vòng cung cho người đang tới lượt" là MỘT trong nh
     DUNG: Chỗ đọc thật: GameBaseController.js:73-74 (`o = e.rmT; o /= 1e3`), LiengController.js:184 và LiengController.js:455. Bốn tác dụng: (a) gS != 4 → đếm ngược trước khi chia của cả bàn (GameBaseController.js:119); (b) gS = 4 → vòng cung của người có pS =
   ! cmd 202 . ps[].As — kiểu ghi là "object {vip, gold, chip, safe}": Ở gói 202 không có một dòng nào đọc vip/gold/chip/safe của ps[].As (bốn tên đó chỉ được đọc ở REFRESH_MONEY — GameController.js:336-344, BaseScene.js:359-367). Ghi kiểu như vậy làm backend tưởng phải bơm đủ bốn ô. Thứ client THẬT SỰ cần là As phải là
     DUNG: As: object bắt buộc khác null, NỘI DUNG không được đọc ở 202. Gửi `{}` là đủ. Vai trò duy nhất của nó là làm cái hộp để client nhét rM vào (GameController.js:490-493) rồi lấy lại ở PlayerView.js:345-346.
   ! cmd 202 . b — "dùng ở 3 chỗ": Đếm thiếu, và chỗ "giá trị bù khi ps[].cb vắng mặt" bị nói nhẹ hơn thực tế. Ở LiengController.js:694-696, khi cb vắng mặt client không chỉ vẽ chip bằng `b` mà còn TỰ TRỪ tiền người chơi: `s.setMoney(s._money - this.bet)`. Nếu server đã trừ ante khỏi 
     DUNG: b dùng ở 5 chỗ: (1) GameController.setGameConfig:440 (this.bet, GamePlayManager.bet ở :454); (2) mẫu số vẽ chip `1.3 * this.bet` (LiengController.js:933, :935); (3) đường bù khi cb vắng mặt — vừa `r.setMoney(this.bet)` vừa `s.setMoney(s._money - this
   ! cmd 202 . ps[].pS — tác dụng (c) "VỚI CHÍNH MÌNH: quyết định hàng nút nào hiện ra": Đúng nhưng thiếu điều kiện, mà bài đã dặn phải ghi rõ nhánh. Khối switch quyết định hàng nút (LiengController.js:478-490) nằm TRONG `if (d.isReconnect)` ở :477 — chỉ chạy khi re = true. Người xem thường (re = false/thiếu) không đi qua nhánh này. Thêm
     DUNG: (c) chỉ áp dụng khi gS = 4 VÀ re = true. Đường truyền: ps[].pS → addPlayerWithDict (GameController.js:472) → addPlayer → addInfo tham số 5 → PlayerView.state (PlayerView.js:341) → switch ở LiengController.js:478. TURN → hiện listBtnMain; FOLD → isUpB
   ! cmd 202 . tfeg: Ghi là "Thời lượng pha kết thúc ván, chia 1e3 thành timeToFinish" — đọc thì đúng, nhưng câu này làm backend tưởng mình điều khiển được độ dài pha chốt ván của Liêng. Grep toàn bộ: `timeToFinish` được đặt ở GameBaseController.js:88 và :106/:108 nhưng 
     DUNG: tfeg: đọc ở GameBaseController.js:86-88 và :105-109 (vắng mặt thì mặc định 5), cất vào this.timeToFinish, và Liêng KHÔNG BAO GIỜ dùng tới. Gửi bao nhiêu cũng không đổi nhịp 6 giây của Liêng.
   ! cmd 202 . gS = 5 — "ẩn nút Sẵn sàng": Kết luận đúng nhưng dẫn nhầm cơ chế, và vì dẫn nhầm nên bỏ mất một hành vi ngược. Chỗ ẩn nút ở GameBaseController.js:128-131 chỉ chạy khi `4 == e.gS`. Với gS = 5 thì state = WAITING, nên GameBaseController.js:155-169 lại BẬT readyBtn (và nếu người ch
     DUNG: gS = 5: state = WAITING; readyBtn bị bật ở GameBaseController.js:162 rồi mới bị tắt ở LiengController.js:559-561; lệnh Sẵn sàng tự động VẪN có thể bay lên ở GameBaseController.js:163-165. Backend phải chịu được việc nhận lệnh 5/698 từ một người vừa v
   ! cmd 702 . fP.mX và ps[].mX — "Chỉ được đọc khi iw = true": Ô mX được lấy ra vô điều kiện ở LiengController.js:1097 (`o = t.mX`, nằm trong khối var chung). Cái bị chặn bởi iw là chỗ DÙNG: `u.setMoney(o)` ở :1134, nằm trong nhánh `if (…, i)` mở ở :1121-1122.
     DUNG: mX: đọc vô điều kiện ở :1097; chỉ được dùng để vẽ MoneyUI bay lên ở :1134 khi iw = true. (Sai nhỏ, không đổi việc backend phải làm, nhưng bản hợp đồng tự đặt kỷ luật "ghi rõ nhánh điều kiện" nên chỗ này lệch chuẩn của chính nó.)
  -- O BI SOT (quan trong hon) --
   + cmd 702 . cmd  @WSCardGameHandle.js:393
     Mã lệnh 702 nằm TRONG thân gói, không chỉ ở phong bì. WSCardGameHandle.onExtensionResponse lấy `var i = e.cmd` từ chính object thân gói rồi mới định tuyến; giá trị đó đi tiếp làm tham số `e` của LiengController.onReceiveMessage:278 và là biểu thức củ
     thieu: Thiếu thì `i` = undefined, switch ở WSCardGameHandle.js:394 rơi vào default, LiengController.onReceiveMessage:279 không khớp case nào. Gói bay tới nơi rồi bị bỏ im lặng: không chốt ván, không chia tiền, không hoạt cảnh, bàn treo mãi ở trạng thái đang chơi. Không có exception, không có log. Áp dụng c
   + cmd 202 . cH[].fu  @ChatController.js:290
     Tên hiển thị của người gửi trong từng dòng lịch sử chat. Client đọc ba lần: lọc trùng/lọc spam ở ChatController.js:289-290, rồi lấy làm tên hiện lên ở :309-311. Bản hợp đồng chỉ ghi ô gốc `cH` là "Lịch sử chat trong bàn" mà không mô tả một ô con nào 
     thieu: Ô này bị đọc KHÔNG có bảo vệ: `t[a].fu.localeCompare(...)` ở ChatController.js:290, và cờ isEnableHideChatInvalid mặc định = true (ChatController.js:92). Thiếu fu (hoặc gửi số thay vì chuỗi) là TypeError. Vị trí nổ mới là chỗ chết người: GameController.onGetInGameTableInfo:419 gọi loadChatHistory, m
   + cmd 202 . cH[].mgs  @ChatController.js:337
     Nội dung câu chat của từng dòng lịch sử. Đọc ở ChatController.js:289-290 (lọc trùng/lọc spam), :337 (kiểm có phải emoji không), :339 (cắt dấu ":" để chạy Spine emoji) và :350 (đổ vào nhãn).
     thieu: isEmoji(undefined) và các bước lọc ở :289-290 nhận undefined; nhẹ thì mọi dòng chat cũ hiện rỗng, nặng thì ném trong isEmoji/replace và giết cả gói 202 y như trường hợp fu. Lưu ý chính tả: ô là `mgs`, KHÔNG phải `msg` — trùng quy ước với ô lỗi ở LiengController.js:281.
   + cmd 202 . cH[].uid  @ChatController.js:323
     ID người gửi của dòng chat. Chỉ được dùng khi cờ GamePlayManager.isChatTxIdOk bật (ChatController.js:319): lúc đó client THAY tên hiển thị bằng uid (`m = c.uid` ở :324) để tra bảng top.
     thieu: Có bảo vệ (`!isNullOrEmpty(c.uid)` ở :323) nên không sập, nhưng thiếu thì nhánh đổi-tên-theo-uid không chạy và màu/hạng của dòng chat cũ khác với dòng chat mới (dòng mới đi qua GameController.processIngameUserChat có đủ uid). Lịch sử và chat trực tiếp hiện không đồng bộ.
   + cmd 202 . cH[].dn  @ChatController.js:310
     Tên hiển thị DỰ PHÒNG của dòng chat. ChatController.js:310 viết `g = c.fu; if (g || (g = c.dn), …)` — khi fu rỗng/falsy thì lấy dn thay thế.
     thieu: Nếu backend gửi fu = "" mà không có dn thì `g` vẫn rỗng, điều kiện `void 0 !== g` ở :310 vẫn đúng nên dòng chat được bật nhưng hiện không tên; nếu cả fu lẫn dn đều thiếu thì đã nổ trước đó ở :290. Thực dụng: gửi cả hai ô giống nhau cho mỗi dòng lịch sử là né hết.
  nhan xet: SOÁT BẰNG CÁCH MỞ LẠI TỪNG DÒNG, KHÔNG ĐỌC LƯỚT.

Phần làm tốt — tôi xác nhận đúng, đã mở tận nơi:
- Toàn bộ 21 ô của cmd 702 (fP, ps[], pots[], mX gốc, tP) và 28 ô của cmd 202 đều CÓ THẬT và số dòng dẫn gần như chính xác. Tôi liệt kê độc lập mọi property được đọc trên hai gói rồi đối chiếu: ngoài ô `cmd` của 702 và bốn ô con của `cH`, không còn ô nào bị bỏ sót ở TẦNG GỐC và TẦNG ps[].
- Những chỗ tinh vi nhất họ bắt đúng: `fP` bắt buộc nằm ngoài `ps` (:1024-1032 gọi updateUserFinishGame hai lượt riêng); `tP` vô nghĩa ở 702 (mọi đường dùng `o` đều bị chặn bởi `0 == n` ở :940 và :959); ba ô đọc

```
