// The cc30 slot family as the panel names it (docs/cong/go88/THEM-SLOT-KTEK.md): ONE entry a version, and nothing else in the
// panel needs changing when a version joins. The server decides what exists — which versions run (Games.Slots.Cc30.Cc30Slots.All),
// which orders each takes (ICc30Slot.Orders), what its pools are; this file only puts Vietnamese on it.
//
// A version missing here is served all the same - the host runs it and the players play it - but the panel has no page for it and
// names it "Slot cc30 <gid>", its orders "Lệnh #<kind>": the entry here is what gives it a page, a name and Vietnamese orders.

export interface Cc30SlotName {
  /** As the owner reads it, with the portals it runs on. */
  name: string
  /** A picture for its badge, under public/; none: the badge draws its initials. */
  badge?: string
  /** The design return, the jackpot counted in, in percent, and where it is written (the Slot pages show it against the real one). */
  rtp: number
  rtpSource: string
  /** What an order kind means, keyed as orderKey below: "<kind>" or "<kind>:<tier>". */
  orders: Record<string, string>
  /** The version's own pictures, so its page looks like the game; a version without them gets the page in the system's colours alone. */
  art?: Cc30SlotArt
}

/**
 * What a version's page draws its spins with (docs/cong/go88/THEM-SLOT-KTEK.md §6). The pictures are the client's own, copied byte
 * for byte into public/cc30/<gid>/ with a SOURCES.md beside them; a symbol is public/cc30/<gid>/symbol-<code>.png, where the code is
 * the version's own (Games.Slots.<Version>Symbols), which is what the server sends in a grid's cells.
 *
 * 🔴 No shape here: how many reels a grid has and how tall they are comes from the grid the server sent, never from this block. A
 * version's free game can be a different shape from its paid spin (Ngũ Long 9987 spins 5×3 and gives free spins on [3, 4, 4, 4, 3]),
 * and a reel shorter than the tallest carries code 0 where it has no cell — the page draws nothing there and centres the reel.
 */
export interface Cc30SlotArt {
  /** Where the pictures live, under public/, without a trailing slash. */
  dir: string
  /** The game's own title art, drawn in the head of the page; leave it out for a version with none. */
  title?: string
  /** The version's one colour, "r, g, b": the page tints its own frames with it and never the system's surfaces. */
  accent: string
  /** What each symbol code is, in Vietnamese: the cell's tooltip and its alt text. A code missing here draws as "Ký hiệu <code>". */
  symbols: Record<number, string>
  /** Codes that fill a whole reel: a reel showing one in every row is drawn once, tall, as the game draws it. */
  tall?: number[]
  /** A code the game draws with another picture on one reel (the Witcher: Triss on reel 1, Yennefer on reel 5). */
  swapped?: { code: number; reel: number; file: string; name: string }[]
  /**
   * Codes that have no picture because the game draws nothing there: the empty cell of a board the game fills as it goes
   * (Bí Mật Cleopatra's bonus board, code 15). The page draws the cell empty and still names it; a code left out of this list
   * and of public/cc30/<gid>/ would ask the browser for a file that is not there.
   */
  blank?: number[]
  /** The sub-symbol a grid marks cells with (the Witcher's twin swords), as marks names them. */
  mark?: { file: string; name: string }
  /**
   * A version whose marked cells are TALL BOXES rather than a sub-symbol: the page frames them instead of drawing a corner
   * picture, in gold for the cells the grid also lists in gilt. The two strings say what each kind is, for the cell's tooltip.
   */
  boxes?: { silver: string; gold: string }
}

export const CC30_SLOTS: Readonly<Record<number, Cc30SlotName>> = {
  620: {
    name: 'The Witcher (Hitclub/Go88)',
    // The wolf medallion: the game's own mark, and the one symbol that reads at badge size (the portraits do not).
    badge: '/cc30/620/symbol-9.png',
    rtp: 95.12,
    rtpSource: 'WitcherRtpTests: 95,12% ở mức cược rẻ nhất, 94,94% ở mức đắt nhất (hũ tính cả)',
    orders: {
      '1:4': 'Nổ hũ GRAND',
      '2': 'Vòng quay miễn phí (8 lượt)',
      '3': 'Không trúng gì',
    },
    art: {
      dir: '/cc30/620',
      title: '/cc30/620/title.png',
      // The game's own red (BG_MainG, the frame of the reels); the page's figures stay on the system's surfaces.
      accent: '190, 49, 49',
      symbols: {
        1: 'Ciri', 2: 'Renfri', 3: 'Sabrina', 4: 'Jaskier', 5: 'Đá quý', 6: 'Túi vàng', 7: 'Bản đồ', 8: 'Sách',
        9: 'Huy hiệu sói', 10: 'Móng vuốt', 11: 'Đinh ba cạnh', 12: 'Scatter — bình thuốc (3 cái: 8 lượt miễn phí)',
        13: 'Wild Geralt (phủ cả cuộn)', 14: 'Wild Triss (nhân theo thanh phép)',
      },
      tall: [13],
      swapped: [{ code: 14, reel: 4, file: 'symbol-14b.png', name: 'Wild Yennefer (nhân theo thanh phép)' }],
      mark: { file: 'mark.png', name: 'Song kiếm — đủ 5 cuộn thì nổ hũ' },
    },
  },
  621: {
    name: 'Hắc Thoại Ngộ Không (Hitclub/Go88)',
    // Wukong himself: the wild, and the only symbol that reads at badge size.
    badge: '/cc30/621/symbol-10.png',
    rtp: 95.35,
    rtpSource: 'NgoKhongRtpTests, 30.000.000 lượt mỗi đầu thang (27/12): 95,3475 % ± 0,1651 % ở mức "b0" và 95,3411 % ± 0,1658 % ở mức "10" — hũ tính cả; như nhau ở cả mười một mức vì mầm hũ là 400 lượt cược ở mức nào cũng vậy',
    orders: {
      '1:4': 'Nổ hũ GRAND (diệt đủ sáu Yêu Vương)',
      '2': 'Vòng quay miễn phí',
      '3': 'Không trúng gì',
    },
    art: {
      dir: '/cc30/621',
      // The gold of its jackpot bar (Sprites/9831_UI_Jackpot_BG.jpg); the page's figures stay on the system's surfaces.
      accent: '255, 212, 117',
      symbols: {
        2: 'Giáp Hầu Vương', 3: 'Mũ giáp', 4: 'Giày giáp', 5: 'Mặt nạ quỷ', 6: 'Thạch thú', 7: 'Chuông đá',
        10: 'Wild Ngộ Không (chỉ cuộn 2-3-4)', 11: 'Scatter — cổng trời (3 cái: 5 lượt miễn phí, 4: 7, 5: 10)',
        21: 'Tiểu yêu lam', 22: 'Tiểu yêu lục', 23: 'Tiểu yêu tím',
        31: 'Yêu Vương 1 — gấu nâu (×10)', 32: 'Yêu Vương 2 — lợn vàng (×14)', 33: 'Yêu Vương 3 — lực sĩ trọc (×24)',
        34: 'Yêu Vương 4 — lão tóc bạc (×50)', 35: 'Yêu Vương 5 — quỷ đỏ (×70)',
        36: 'Yêu Vương 6 — sói bạc (×100), giết là nổ hũ',
        40: 'Nhị Lang Thần — nhiệm vụ ẩn, giết thì hũ gấp ba mầm',
      },
    },
  },
  622: {
    name: 'Sắc Xuân Chợ Tết (Hitclub/Go88)',
    // The red envelope: the dearest symbol, the one the left mascot eats, and the only one that still reads at badge size.
    badge: '/cc30/622/symbol-2.png',
    rtp: 94.72,
    rtpSource: 'SacXuanChoTetRtpTests: 94,74% ở mức cược 7 và 94,61% ở mức 1, mỗi mức 8.000.000 lượt (hũ tính cả)',
    orders: {
      '1:4': 'Nổ hũ GRAND (mở vòng miễn phí, lượt đầu của vòng có 3 ký hiệu hũ)',
      '2': 'Vòng quay miễn phí (10 lượt)',
      '3': 'Không trúng gì',
    },
    art: {
      dir: '/cc30/622',
      title: '/cc30/622/title.png',
      // The envelope's own red, the Tết red of the whole scene: the mean of every red pixel of symbol-2.png.
      accent: '210, 59, 27',
      symbols: {
        2: 'Bao lì xì (mèo bên trái nuốt: +1 hệ số trái)', 3: 'Túi vàng (hổ bên phải nuốt: +1 hệ số phải)',
        4: 'Bánh tét', 5: 'Bánh chưng', 6: 'Quả quýt', 7: 'Giỏ hoa cúc',
        8: 'Chữ A', 9: 'Chữ K', 10: 'Chữ J', 11: 'Chữ Q',
        12: 'Wild — chữ Hỷ (chỉ cuộn 2–5, thay mọi ký hiệu trả tiền)',
        13: 'Scatter — gian hàng chợ Tết (3 cái: 10 lượt miễn phí; trong vòng, mỗi cái thêm 1 lượt)',
        14: 'Ký hiệu hũ (chỉ ra ở vòng miễn phí; 3 cái nổ GRAND)',
      },
    },
  },
  623: {
    name: 'Linh Châu Ất Tỵ (Hitclub/Go88)',
    // The snake of the year, which is the Wild: the one symbol that reads at badge size (the fruit and the envelopes do not).
    badge: '/cc30/623/symbol-9.png',
    rtp: 95.04,
    rtpSource: 'LinhChauRtpTests, 2.000.000 lượt tính tiền (28/12): tính đủ tổ hợp ra 95,036 %, đo ra 95,256 % — hũ tính cả; như nhau ở cả mười mức vì mầm hũ là 500 lượt cược ở mức nào cũng vậy',
    orders: {
      '1:4': 'Nổ hũ GRAND (ba Cây Phát Tài)',
      '2': 'Vòng quay miễn phí (8 lượt)',
      '3': 'Không trúng gì',
    },
    art: {
      dir: '/cc30/623',
      // The Tết red of its jackpot bar (_autoatlas/trang_1d9e897fd/9848_Frame_Jackpot.png); the page's figures stay on the
      // system's surfaces.
      accent: '192, 36, 7',
      symbols: {
        1: 'Thỏi vàng', 2: 'Như ý', 3: 'Rắn ngọc', 4: 'Pháo xuân', 5: 'Bao lì xì', 6: 'Nút thắt hồng', 7: 'Dưa hấu',
        8: 'Quả quýt', 9: 'Wild — rắn Ất Tỵ (thay mọi ký hiệu trừ Cây Phát Tài)',
        10: 'Cây Phát Tài — chỉ cuộn 2-3-4 của lượt miễn phí, ba cây là nổ hũ',
      },
    },
  },
  624: {
    name: 'Ăn Khế Trả Vàng (Hitclub/Go88)',
    // Chim phượng Wild: ảnh duy nhất đọc được ở cỡ huy hiệu (bốn người trong khung nhìn na ná nhau).
    badge: '/cc30/624/symbol-11.png',
    rtp: 95.32,
    rtpSource: 'AnKheTraVangRtpTests: 95,32% ở cả năm mức cược (hũ tính cả)',
    orders: {
      '1:4': 'Chim Thần Nhả Ngọc — nổ hũ GRAND',
      '1:3': 'Chim Thần Nhả Ngọc — nổ hũ MAJOR',
      '1:2': 'Chim Thần Nhả Ngọc — nổ hũ MINOR',
      '1:1': 'Chim Thần Nhả Ngọc — nổ hũ MINI',
      '2': 'Đảo Vàng — mở vòng quay miễn phí (người chơi chọn chim)',
      '3': 'Chim Thần Nhả Ngọc — bàn xu không can thiệp',
      '4': 'Không trúng gì',
    },
    art: {
      dir: '/cc30/624',
      // Nền trời của game (9998_BG_MainG.jpg); hình số liệu vẫn nằm trên nền của hệ thống.
      accent: '53, 166, 234',
      symbols: {
        1: 'Người em (10)', 2: 'Vợ người em (J)', 3: 'Người anh (7)', 4: 'Vợ người anh (9)',
        5: 'Cây khế (3)', 6: 'Túi vàng (6)', 7: 'Mảnh vườn (5)', 8: 'Túp lều (2)', 9: 'Giếng nước (8)',
        10: 'Khóm tre (4)', 11: 'Wild chim phượng (K) — nhân hệ số trong vòng miễn phí',
        12: 'Scatter khế (A) — 3 cái ở cột 2, 3, 4 mở Đảo Vàng',
        13: 'Bonus túi vàng (R) — 3 cái ở cột 2, 3, 4 mở Chim Thần Nhả Ngọc',
      },
    },
  },
  625: {
    name: 'Sơn Tinh Thuỷ Tinh (Hitclub/Go88)',
    // Mị Nương, the Wild of the three side reels: the one symbol of the game a badge-sized picture still reads.
    badge: '/cc30/625/symbol-11.png',
    rtp: 95.10,
    rtpSource: 'SonTinhThuyTinhRtpTests: 95,10% ở mọi mức cược (hũ tính cả) — sáu mức chia cùng một quỹ hũ 1%',
    orders: {
      '1:4': 'Nổ hũ GRAND',
      '2': 'Vòng quay miễn phí',
      '3': 'Mini game 15 rương',
      '4': 'Không trúng gì',
    },
    art: {
      dir: '/cc30/625',
      // Thuỷ Tinh's water blue (symbol-11c.png), which is also the blue behind the reels in the game; the game's gold is left to
      // the system's own lit cell, so a win still stands out against the frame.
      accent: '32, 120, 192',
      symbols: {
        1: 'Vua Hùng', 2: 'Voi', 3: 'Ngựa', 4: 'Gà', 5: 'Hổ', 6: 'Gấu', 7: 'Bánh chưng', 8: 'Gạo nếp', 9: 'Cá', 10: 'Cua',
        11: 'Wild Mị Nương', 12: 'Scatter — Sơn Tinh và Thuỷ Tinh (3 cái: vòng quay miễn phí)',
        13: 'Bonus — rương báu (3 cái: mini game)',
      },
      // A Wild fills a whole reel, and only reel 2 or reel 4 (SonTinhThuyTinhReels.IsBigWildReel).
      tall: [11],
      swapped: [
        { code: 11, reel: 1, file: 'symbol-11b.png', name: 'Wild Sơn Tinh (phủ cả cuộn 2)' },
        { code: 11, reel: 3, file: 'symbol-11c.png', name: 'Wild Thuỷ Tinh (phủ cả cuộn 4)' },
      ],
    },
  },
  627: {
    name: 'Ngũ Long (Hitclub/Go88)',
    // The wild's dragon head: the game's own mark, and the only picture that still reads at badge size.
    badge: '/cc30/627/symbol-13.png',
    rtp: 95.06,
    rtpSource: 'NguLongRtpTests: 95,06% ở mức cược rẻ nhất, 94,98% ở mức đắt nhất (hũ tính cả)',
    orders: {
      '1:4': 'Nổ hũ KIM TÀI (GRAND)',
      '1:3': 'Nổ hũ NGÂN LỘC (MAJOR)',
      '2': 'Vòng quay miễn phí (người chơi chọn rồng)',
      '3': 'Không trúng gì',
    },
    art: {
      dir: '/cc30/627',
      // The violet of the game's own loading art (Sprites/BG_Loading.jpg, hue 292°), lightened so it reads on dark surfaces.
      accent: '150, 46, 172',
      symbols: {
        1: 'Phượng Hoàng', 2: 'Kỳ Lân', 3: 'Cá chép', 4: 'Rùa vàng', 5: 'Bao lì xì',
        6: 'A', 7: 'K', 8: 'Q', 9: 'J', 10: '10', 11: '9',
        12: 'Scatter — đồng tiền vàng (3 cái trở lên tính từ cuộn 1: mở vòng quay miễn phí)',
        13: 'Wild đầu rồng (chỉ cuộn 2, 3, 4; mang hệ số nhân ×1…×40)',
      },
      mark: { file: 'mark.png', name: 'Biểu tượng hũ — đủ 4 cuộn nổ NGÂN LỘC, đủ 5 cuộn nổ KIM TÀI' },
    },
  },
  628: {
    name: 'Kho Báu Tứ Linh (Hitclub/Go88)',
    // The gold dragon: the game's dearest symbol and the one that still reads at badge size.
    badge: '/cc30/628/symbol-9.png',
    rtp: 95.01,
    rtpSource: 'TuLinhRtpTests: 95,06% ở bậc mua 1 và 95,05% ở bậc mua 5, thấp nhất 94,96% (hũ tính cả)',
    orders: {
      '1:4': 'Bát vàng nổ hũ GRAND (chỉ mở khoá từ bậc mua 3)',
      '1:3': 'Bát vàng nổ hũ MAJOR (chỉ mở khoá từ bậc mua 3)',
      '1:2': 'Bát vàng nổ hũ MINOR',
      '1:1': 'Bát vàng nổ hũ MINI',
      '2': 'Mở lựa chọn vòng miễn phí (FREE GAME 8 lượt hoặc TOP UP 6 lượt)',
      '3': 'Không trúng gì',
    },
    art: {
      dir: '/cc30/628',
      // The indigo of the game's own main-game art (Sprites/_6/BG_MainG.jpg, hue 263°), lightened so it reads on dark surfaces.
      accent: '137, 87, 217',
      symbols: {
        1: 'Cá chép vàng (luôn là bản vàng)',
        2: 'Rùa', 3: 'Rùa vàng', 4: 'Hổ', 5: 'Hổ vàng', 6: 'Phượng', 7: 'Phượng vàng', 8: 'Rồng', 9: 'Rồng vàng',
        10: 'Chữ A', 11: 'Chữ K', 12: 'Chữ Q',
        13: 'Wild — cầu lửa (chỉ cuộn 2, 3, 4; có cơ hội mở bát vàng)',
        14: 'Scatter — cầu xanh mang giá trị (đủ 6 cái: mở lựa chọn vòng miễn phí)',
        15: 'Ngọc xanh — vừa là Wild vừa trả cả phần Scatter của phiên (FREE GAME); ngọc xanh lá của TOP UP',
        16: 'Ngọc vàng của TOP UP — lấy cả bàn sau khi ngọc xanh của lượt đó rơi xong',
        17: '+1 lượt (TOP UP)',
      },
    },
  },
  629: {
    name: 'Cung Hỷ Phát Tài (Hitclub/Go88)',
    // Trâu vàng: ký hiệu trả cao nhất, và là ảnh đọc được ở cỡ huy hiệu (chữ trên mặt chiêng thì không).
    badge: '/cc30/629/symbol-1.png',
    rtp: 94.99,
    rtpSource: 'CungHyPhatTaiRtpTests: 94,99% trên 2.000.000 lượt ở mức cược 4 (hũ tính cả); mức nào cũng như nhau vì mọi khoản trả, mầm và phần góp đều là số xu chẵn ở cả sáu mức',
    orders: {
      '1:4': 'Nổ hũ GRAND (đi qua vòng quay miễn phí)',
      '1:3': 'Nổ hũ MAJOR (đi qua vòng quay miễn phí)',
      '1:2': 'Nổ hũ MINOR (đi qua vòng quay miễn phí)',
      '1:1': 'Nổ hũ MINI (đi qua vòng quay miễn phí)',
      '2': 'Vòng quay miễn phí (10 lượt)',
      '3': 'Thu xu lớn nhất trên thanh thưởng',
      '4': 'Không trúng gì',
    },
    art: {
      dir: '/cc30/629',
      // Màu đỏ của chính game: trung bình 5.007 điểm ảnh đỏ (hue < 18°) của bao lì xì và câu đối, hai ký hiệu đỏ duy nhất.
      // Vàng thì để dành cho ô ăn tiền của hệ thống (--sl-gold), nếu không thì cả lưới một màu vàng.
      accent: '190, 22, 26',
      symbols: {
        1: 'Trâu vàng', 2: 'Cá vàng', 3: 'Cóc ngọc', 4: 'Ngọc Như Ý', 5: 'Bao lì xì', 6: 'Câu đối',
        7: 'Chữ A', 8: 'Chữ K', 9: 'Chiêng — thay mọi ký hiệu, và thu ô thanh thưởng ngay trên cuộn của nó',
        10: 'Chữ Q', 11: 'Wild đồng tiền — rơi nguyên cuộn ba ô, không bao giờ một ô',
      },
    },
  },
  630: {
    name: 'Bí Mật Cleopatra (Hitclub/Go88)',
    // Pharaoh, the dearest symbol: a face reads at badge size where the card letters do not.
    badge: '/cc30/630/symbol-1.png',
    rtp: 95.1,
    rtpSource: 'CleopatraRtpTests, 30.000.000 lượt mỗi đầu thang: 95,10 % (quay tính tiền 34,02 % + miễn phí 45,35 % + bonus 13,75 % + hũ 1,98 %) — như nhau ở cả năm mức cược vì mầm hũ là 500 lượt cược ở mức nào cũng vậy; gamble trả lại đúng 100 %, không kéo tỉ lệ máy',
    orders: {
      '1:4': 'Nổ hũ GRAND (mở vòng miễn phí rồi Wild phủ cả 5 cuộn)',
      '2': 'Vòng quay miễn phí (10 lượt, hệ số nhân 1→10)',
      '3': 'Vòng bonus giữ-và-quay (5 con Bọ)',
      '4': 'Không trúng gì',
    },
    art: {
      dir: '/cc30/630',
      // Vàng trội của nền bản này (Sprites/bg_Cleo.png); hình số liệu vẫn nằm trên nền của hệ thống.
      accent: '216, 179, 79',
      symbols: {
        1: 'Pharaoh', 2: 'Horus', 3: 'Anubis', 4: 'Kim tự tháp', 5: 'Ankh',
        6: 'Bài A', 7: 'Bài K', 8: 'Bài Q', 9: 'Bài J', 10: 'Bài 10',
        11: 'Scatter — mặt nạ pharaoh (3 cái ở cuộn 2-3-4: 10 lượt miễn phí)',
        12: 'Con Bọ (5 con: mở vòng bonus; trên bàn bonus mỗi con giữ một số xu)',
        13: 'Wild Cleopatra (chỉ vòng miễn phí; đủ 5 cuộn thì nổ hũ)',
        14: 'Thần RA (chỉ bàn bonus: gom hết Bọ đang có rồi giữ tổng)',
        15: 'Ô trống của bàn bonus',
      },
      blank: [15],
    },
  },
  631: {
    name: 'Nhịp Điệu Sân Cỏ (Hitclub/Go88)',
    // The red shirt: the game's dearest symbol and the one that still reads at badge size (the letters do not).
    badge: '/cc30/631/symbol-1.png',
    rtp: 95.13,
    rtpSource: 'PitchRhythmRtpTests: 95,13% trên 2.000.000 lượt ở mức cược 7 (hũ tính cả)',
    orders: {
      '1:4': 'Nổ hũ GRAND (mở vòng miễn phí rồi nổ ở lượt thứ hai)',
      '2': 'Vòng quay miễn phí (7 lượt)',
      '3': 'Không trúng gì',
    },
    art: {
      dir: '/cc30/631',
      title: '/cc30/631/title.png',
      // The pitch's own green (Sprites/9710_BG_WCMM.png, the turf inside the reel frame).
      accent: '50, 191, 95',
      symbols: {
        1: 'Áo đỏ', 2: 'Găng thủ môn', 3: 'Giày đinh', 4: 'Thẻ đỏ', 5: 'Bình nước', 6: 'Còi trọng tài',
        7: 'Chữ A', 8: 'Chữ K', 9: 'Chữ Q', 10: 'Chữ J',
        11: 'Scatter — bóng lửa (2 quả: 7 lượt miễn phí; mỗi quả 1 điểm thanh)',
        12: 'Wild phụ (Clutch rắc ra, đứng một mình cũng trả)',
        13: 'Wild Maple — hươu, phủ cả cuộn 1 (hệ số nhân ×2–×7)',
        14: 'Wild Zayu — báo, phủ cả cuộn 3 (thưởng nóng ×1–×7 tổng cược)',
        15: 'Wild Clutch — đại bàng, phủ cả cuộn 5 (1–5 Wild phụ)',
      },
      tall: [13, 14, 15],
    },
  },
  632: {
    name: 'Thỏ Ngố (Hitclub/Go88)',
    // The orange Thập Cẩm mooncake: the game's own sign, and a symbol that still reads at badge size (the letters do not).
    badge: '/cc30/632/symbol-11.png',
    rtp: 95.09,
    rtpSource: 'ThoNgoRtpTests: 95,09 % trên 2.000.000 lượt ở mức cược 7 (hũ tính cả)',
    orders: {
      '1:4': 'Nổ hũ GRAND (mở vòng miễn phí rồi ném bánh vào Hộp May Mắn tới khi nổ, có thể nổ nhiều lần)',
      '2': 'Vòng quay miễn phí (6 lượt)',
      '3': 'Không trúng gì',
    },
    art: {
      dir: '/cc30/632',
      title: '/cc30/632/title.png',
      // The gold of the game's own title art and of its Thập Cẩm mooncake (rgb 237, 162, 39).
      accent: '237, 162, 39',
      symbols: {
        1: 'Lân', 2: 'Đèn lồng', 3: 'Trống', 4: 'Ấm trà',
        5: 'Chữ A', 6: 'Chữ K', 7: 'Chữ Q', 8: 'Chữ J',
        9: 'Scatter — hộp quà đỏ in mặt trăng vàng (3 cái trở lên: 6 lượt miễn phí; 4 cái thêm 3×, 5 cái thêm 10× tổng cược)',
        10: 'Cột WILD — hộp quà đủ bốn bánh thì cả cuộn thành WILD (hệ số 1 + số bánh Matcha)',
        11: 'Bánh Thập Cẩm — thưởng nóng 0,5× tổng cược',
        12: 'Bánh Khoai Môn — ở lại trên bàn thêm 1 lượt',
        13: 'Bánh Matcha — hệ số ×2 cho dòng có nó',
        14: 'Bánh Tuyết — WILD thường',
      },
      tall: [10],
    },
  },
  633: {
    name: 'Khủng Long (Hitclub/Go88)',
    // The T-Rex: the game's own face, and the one symbol that still reads at badge size (the food does not).
    badge: '/cc30/633/symbol-1.png',
    rtp: 94.79,
    rtpSource: 'KhungLongRtpTests: 94,79% lượt thường trên 2.000.000 lượt ở mức cược 7, và 94,80% cho vòng MUA (340 xu) trên 40.000 lượt — bản này KHÔNG có hũ, nên đây là tất cả',
    // 🔴 Cả hai lệnh chỉ áp cho lượt THƯỜNG (bậc phụ 0). Lượt mua (bậc phụ 1) đã trả tiền để có vòng miễn phí, nên nó không
    // nhận lệnh nào; lệnh đang chờ vẫn nằm đó cho lượt thường kế tiếp, không bị ăn mất (KhungLongGame.Fits).
    //
    // 🔴 AUTO THUA thì KHÁC: nó vẫn bắt lượt mua. Lệnh nhắm một lượt, còn auto thua là tỉ lệ trên mọi lượt người chơi bấm —
    // một cái nút mua bước qua được nó là cái phanh không giữ. Lượt mua trúng auto thua vẫn MỞ đủ 5 vòng (đó là thứ đã bán)
    // nhưng không vòng nào ăn gì và không vòng nào đẻ thêm vòng: cả phiên trả 0 xu (KhungLongSession.Starved).
    orders: {
      '1': 'Vòng quay miễn phí (5 lượt) — chỉ lượt thường',
      '2': 'Không trúng gì — chỉ lượt thường (lượt mua: dùng Auto thua)',
    },
    art: {
      dir: '/cc30/633',
      // The title reads "AGE OF DINOSAURS": the game's own art. "Khủng Long" is the lobby's name for it, on no picture.
      title: '/cc30/633/title.png',
      // The mint green of the game's own UI bar (_autoatlas/trang_11ecfde09/9809_BG_2.png).
      accent: '59, 241, 186',
      symbols: {
        1: 'T-Rex — khủng long đỏ, ăn thịt',
        2: 'Prota — khủng long xanh lá, ăn lá',
        3: 'Pisou — khủng long xanh dương, ăn cá',
        4: 'Terou — khủng long vàng, ăn quả',
        5: 'Thịt cấp 1 (5 xu một ô)', 6: 'Thịt cấp 2 (10 xu một ô)', 7: 'Thịt cấp 3 (20 xu một ô)',
        8: 'Lá cấp 1 (1 xu một ô)', 9: 'Lá cấp 2 (3 xu một ô)', 10: 'Lá cấp 3 (5 xu một ô)',
        11: 'Cá cấp 1 (2 xu một ô)', 12: 'Cá cấp 2 (5 xu một ô)', 13: 'Cá cấp 3 (10 xu một ô)',
        14: 'Quả cấp 1 (3 xu một ô)', 15: 'Quả cấp 2 (8 xu một ô)', 16: 'Quả cấp 3 (15 xu một ô)',
        17: 'Wild — thay mọi thức ăn, mang màu con ăn nó',
        18: 'Scatter — đủ 3 cái: 5 vòng miễn phí',
        19: 'Mây mưa — ăn vào: thức ăn của chính con đó lên một cấp',
        20: 'Mây giông — ăn vào: CẢ BỐN loại thức ăn lên một cấp',
        21: 'Núi lửa — ăn vào: bắt đầu phun thay vì biến mất',
        22: 'Bão — ăn vào: đổi vài ô thành thức ăn của con đó hoặc thành ô đặc biệt',
        23: 'Núi lửa đang phun — lần rơi sau nó nổ, dọn các ô quanh nó và làm bàn to ra',
        24: 'Ô đã dọn, chưa có gì rơi xuống',
        25: 'Hệ số — trả thẳng ×3 tổng cược',
        26: 'Hệ số — trả thẳng ×5 tổng cược',
        27: 'Hệ số — trả thẳng ×10 tổng cược',
        28: 'Hệ số — trả thẳng ×20 tổng cược',
        29: 'Hệ số — trả thẳng ×50 tổng cược',
        30: 'Hệ số — trả thẳng ×99 tổng cược',
      },
    },
  },
  634: {
    name: 'Sư Tử Hộ Vệ (Hitclub/Go88)',
    // The red guardian lion: the game's dearest symbol and its own face, the one that still reads at badge size (the suits do not).
    badge: '/cc30/634/symbol-3.png',
    rtp: 95.16,
    rtpSource: 'GuardianLionsRtpTests: 95,16 % trên 2.000.000 lượt trả tiền ở mức cược 4 (hũ tính cả)',
    orders: {
      '1:4': 'Nổ hũ GRAND (mở vòng miễn phí rồi góp đủ 20 Scatter)',
      '2': 'Vòng quay miễn phí (ít nhất 5 Scatter; số lượt bằng số Scatter sư tử gom được)',
      '3': 'Không trúng gì',
    },
    art: {
      dir: '/cc30/634',
      // The title reads "GUARDIAN LIONS GigaReel": the game's own art. "Sư Tử Hộ Vệ" is the lobby's name for it, on no picture.
      title: '/cc30/634/title.png',
      // The gold of the game's own title art (rgb 243, 210, 122).
      accent: '243, 210, 122',
      symbols: {
        1: 'Wild — sư tử bên phải biến cả khối thành Wild (không đổi Scatter); sáu ô một đường: 200 xu',
        2: 'Scatter — sư tử bên trái gom; 5 cái trong khung nhìn: mở vòng miễn phí',
        3: 'Sư tử đỏ — đắt nhất (3-4-5-6 ô: 25-50-100-150 xu)',
        4: 'Sư tử tím (20-30-50-100 xu)',
        5: 'Sư tử ngọc (10-15-25-50 xu)',
        6: 'Sư tử trắng ngà (5-8-10-15 xu)',
        7: 'Cơ (2-3-5-8 xu)',
        8: 'Rô (2-3-5-8 xu)',
        9: 'Nhép (1-2-3-5 xu)',
        10: 'Bích (1-2-3-5 xu)',
      },
      mark: { file: 'mark.png', name: 'Huy hiệu hệ số — chỉ có ở vòng miễn phí, nhân đường trả đi qua ô này (×2 … ×10 theo số Scatter đã gom)' },
    },
  },
  635: {
    name: 'Kho Báu Aztec (Hitclub/Go88)',
    // The yellow mask: the game's dearest symbol and the one that still reads at badge size (the card ranks do not).
    badge: '/cc30/635/symbol-200.png',
    rtp: 95.14,
    rtpSource: 'AztecRtpTests: 95,14 % lượt thường trên 1.000.000 lượt ở mức cược 4, và 95,32 % cho vòng MUA (50× cược) trên 100.000 lượt — bản này KHÔNG có hũ, nên đây là tất cả',
    // 🔴 Lệnh nào cũng chỉ áp cho lượt THƯỜNG. Lượt MUA (bậc phụ 2) đã trả 50 lần cược để có vòng miễn phí nên không nhận lệnh
    // nào; lệnh đang chờ vẫn nằm đó cho lượt thường kế tiếp, không bị ăn mất (AztecGame.Fits). Auto thua thì KHÁC: nó vẫn bắt
    // lượt mua, và lượt ấy vẫn mở đủ vòng đã bán nhưng không vòng nào ăn gì (AztecSession.Starved).
    //
    // Ba lệnh thắng lớn là ba bậc biểu ngữ của chính client (winThresholds 10 / 35 / 50 lần cược): mỗi lệnh mở vòng miễn phí
    // rồi rút cho tới khi CẢ VÒNG trả ít nhất chừng ấy — là SÀN, không phải trần.
    orders: {
      '1': 'Vòng quay miễn phí (10 lượt) — chỉ lượt thường',
      '5': 'Vòng miễn phí, thắng từ 50× cược (SUPER MEGA WIN) — chỉ lượt thường',
      '4': 'Vòng miễn phí, thắng từ 35× cược (MEGA WIN) — chỉ lượt thường',
      '3': 'Vòng miễn phí, thắng từ 10× cược (BIG WIN) — chỉ lượt thường',
      '2': 'Không trúng gì — chỉ lượt thường (lượt mua: dùng Auto thua)',
    },
    art: {
      dir: '/cc30/635',
      // The gold of the game's own box frame (textures/symbols/frames/gold_top.png, rgb 250, 191, 61).
      accent: '250, 191, 61',
      symbols: {
        2: 'Wild — thay mọi ký hiệu trừ Scatter; chỉ đứng ở cuộn 2 đến 5',
        3: 'Scatter — đủ 4 cái: 10 vòng miễn phí, mỗi cái thừa thêm 2 vòng',
        100: 'A (4-6-8-10 xu một cách)', 101: 'K (4-6-8-10 xu)', 102: 'Q (1-2-3-4 xu)',
        103: 'J (1-2-3-4 xu)', 104: '10 (1-2-3-4 xu)',
        200: 'Mặt nạ vàng — đắt nhất (3-4-5-6 cuộn: 30-40-60-80 xu một cách)',
        201: 'Mặt nạ đỏ (20-25-50-70 xu)',
        202: 'Đầu thần hồng, mào vàng (10-25-40-60 xu)',
        203: 'Rắn thần tím (8-15-20-30 xu)',
        204: 'Huy hiệu đá xanh (6-10-12-15 xu)',
        205: 'Bùa đá xanh lá (6-10-12-15 xu)',
      },
      // The tall boxes: two to four cells of one reel, which the page frames rather than wearing a corner picture.
      boxes: {
        silver: 'Khung bạc — thắng một lần thì thành khung vàng',
        gold: 'Khung vàng — thắng một lần nữa thì cả khối thành Wild',
      },
    },
  },
}

/** The gids of the family the panel knows a name for, ascending. */
export const CC30_SLOT_IDS: readonly number[] = Object.keys(CC30_SLOTS).map(Number).sort((a, b) => a - b)

export function cc30SlotName(gameId: number): string {
  return CC30_SLOTS[gameId]?.name ?? `Slot cc30 ${gameId}`
}

/** Games.Slots.JackpotTier. */
export const TIER_NAMES: Readonly<Record<number, string>> = { 1: 'MINI', 2: 'MINOR', 3: 'MAJOR', 4: 'GRAND' }

export function orderKey(kind: number, tier: number | null): string {
  return tier === null ? String(kind) : `${kind}:${tier}`
}

/** The version's pictures, or null for one that declares none. */
export function cc30SlotArt(gameId: number): Cc30SlotArt | null {
  return CC30_SLOTS[gameId]?.art ?? null
}

/** The picture of a cell and what it is, taking the reel into account for a code the game swaps there. */
export function cc30Symbol(art: Cc30SlotArt, code: number, reel: number): { src: string; name: string } {
  if ((art.blank ?? []).includes(code)) {
    return { src: '', name: art.symbols[code] ?? `Ký hiệu ${code}` }
  }

  const swapped = art.swapped?.find((s) => s.code === code && s.reel === reel)
  return swapped
    ? { src: `${art.dir}/${swapped.file}`, name: swapped.name }
    : { src: `${art.dir}/symbol-${code}.png`, name: art.symbols[code] ?? `Ký hiệu ${code}` }
}

export function orderName(gameId: number, kind: number, tier: number | null): string {
  const known = CC30_SLOTS[gameId]?.orders[orderKey(kind, tier)]
  return known ?? `Lệnh #${kind}${tier === null ? '' : ` · hũ ${TIER_NAMES[tier] ?? tier}`}`
}
