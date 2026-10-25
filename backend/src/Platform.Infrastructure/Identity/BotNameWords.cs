namespace Platform.Infrastructure.Identity;

/// <summary>
/// The words <see cref="BotNames"/> builds names from: Vietnamese given, middle and family names without their marks, home
/// nicknames, the words people add to a name, a gambler's boasts, moods, English and gamer words, keyboard mashes, the
/// names of stars, and a little mild crudeness — all lowercase a-z, the alphabet of a name (IdentityRules). Weights are
/// relative within a list. Data, not identifiers: the words are Vietnamese because the names are.
/// </summary>
internal static class BotNameWords
{
    public static readonly Weighted<string> MaleGiven = new([
        ("anh", 30), ("minh", 26), ("hoang", 18), ("tuan", 22), ("huy", 22), ("nam", 18), ("duc", 18), ("hai", 18),
        ("hung", 22), ("long", 16), ("phong", 12), ("thanh", 16), ("quang", 12), ("son", 12), ("khoa", 12), ("dat", 14),
        ("dung", 12), ("kien", 10), ("trung", 10), ("tung", 14), ("thang", 10), ("vinh", 8), ("quan", 10), ("phuc", 8),
        ("loc", 10), ("tai", 8), ("tien", 10), ("bao", 10), ("khang", 6), ("khanh", 8), ("cuong", 10), ("hieu", 12),
        ("hao", 5), ("nhat", 4), ("nghia", 6), ("phat", 6), ("quoc", 5), ("sang", 6), ("tam", 5), ("thai", 5),
        ("thinh", 6), ("toan", 6), ("tri", 4), ("viet", 8), ("vu", 10), ("duy", 10), ("an", 8), ("binh", 8),
        ("chien", 4), ("lam", 4), ("hiep", 3), ("hau", 4), ("dong", 4), ("luan", 3), ("manh", 6), ("nhan", 4),
        ("thuan", 4), ("tu", 6), ("danh", 3), ("giang", 3)]);

    public static readonly Weighted<string> FemaleGiven = new([
        ("linh", 20), ("trang", 18), ("ngoc", 16), ("mai", 12), ("thu", 12), ("ha", 12), ("lan", 9), ("huong", 12),
        ("phuong", 12), ("thao", 12), ("nhi", 10), ("hoa", 8), ("hang", 8), ("hanh", 5), ("hien", 6), ("hue", 5),
        ("huyen", 8), ("my", 8), ("nga", 5), ("ngan", 6), ("nhung", 8), ("nhu", 5), ("oanh", 5), ("quynh", 8),
        ("thuy", 8), ("trinh", 5), ("tuyet", 3), ("uyen", 5), ("van", 4), ("xuan", 4), ("yen", 8), ("chi", 5),
        ("giang", 8), ("ly", 6), ("kim", 5), ("loan", 3), ("diep", 3), ("tram", 5), ("vy", 10), ("han", 5), ("anh", 14)]);

    public static readonly Weighted<string> MaleCompound = new([
        ("tuananh", 6), ("ducanh", 6), ("hoanganh", 5), ("vietanh", 4), ("quanganh", 3), ("haianh", 2), ("trunganh", 2),
        ("hoangminh", 5), ("ducminh", 4), ("quangminh", 3), ("nhatminh", 4), ("binhminh", 3), ("tuanminh", 2),
        ("minhduc", 4), ("anhduc", 3), ("trungduc", 2), ("huuduc", 2), ("minhhieu", 3), ("trunghieu", 4), ("duchieu", 2),
        ("manhhung", 3), ("quochung", 3), ("duchung", 2), ("tuanhung", 2), ("thanhhung", 3), ("vanhung", 3),
        ("thanhhai", 3), ("quanghai", 2), ("minhhai", 2), ("duchai", 2), ("ducthang", 3), ("quocthang", 2),
        ("minhthang", 2), ("toanthang", 2), ("ducthanh", 2), ("congthanh", 2), ("tienthanh", 2), ("chithanh", 2),
        ("minhtuan", 3), ("anhtuan", 4), ("quoctuan", 2), ("ductuan", 2), ("thanhtuan", 2), ("thanhtung", 3),
        ("sontung", 3), ("ductung", 2), ("xuantung", 2), ("hoangvu", 3), ("anhvu", 3), ("tuanvu", 2), ("longvu", 2),
        ("quanghuy", 3), ("duchuy", 2), ("quochuy", 2), ("giahuy", 4), ("nhathuy", 2), ("khanhhuy", 2), ("thanhlong", 3),
        ("hoanglong", 3), ("duclong", 2), ("baolong", 3), ("philong", 2), ("thanhnam", 3), ("hoainam", 3),
        ("phuongnam", 2), ("anhkhoa", 3), ("dangkhoa", 4), ("minhkhoa", 3), ("tiendat", 4), ("thanhdat", 4),
        ("quocdat", 2), ("minhdat", 2), ("trungkien", 4), ("duckien", 2), ("giabao", 4), ("quocbao", 3),
        ("thienbao", 2), ("ngocbao", 2), ("minhquan", 3), ("anhquan", 2), ("hongquan", 2), ("minhtri", 2),
        ("ductri", 2), ("huutri", 2), ("vanloc", 2), ("tanloc", 2), ("thanhphong", 2), ("hoaiphong", 2),
        ("quocviet", 2), ("hoangviet", 2), ("ducviet", 2), ("minhvuong", 2), ("quocvuong", 2), ("vanan", 2), ("thanhan", 2),
        ("hoaian", 2), ("ducbinh", 2), ("thanhbinh", 2), ("haibinh", 2), ("vancuong", 2), ("manhcuong", 2), ("quoccuong", 2),
        ("tiendung", 2), ("anhdung", 2), ("vandung", 2), ("hoangduy", 2), ("khanhduy", 2), ("baoduy", 2), ("minhhoang", 2),
        ("huyhoang", 3), ("viethoang", 2), ("vankhang", 2), ("minhkhang", 2), ("duykhanh", 2), ("quockhanh", 2),
        ("vankien", 2), ("anhkiet", 2), ("tuankiet", 2), ("giakiet", 2), ("hoanglam", 2), ("tunglam", 3), ("baolam", 2),
        ("phuocloc", 2), ("thanhloi", 2), ("ducmanh", 2), ("tienmanh", 2), ("hoangnam", 2), ("vannam", 2), ("trongnghia", 2),
        ("minhnhat", 2), ("hongphat", 2), ("tanphat", 2), ("hoangphuc", 2), ("vinhphuc", 2), ("hongphuc", 2),
        ("minhquang", 2), ("dangquang", 2), ("nhatquang", 2), ("hongson", 2), ("thaison", 2), ("ngocson", 2),
        ("minhtai", 2), ("ductai", 2), ("huutai", 2), ("minhtam", 2), ("thanhtam", 2), ("ductam", 2), ("vanthai", 2),
        ("hongthai", 2), ("quangthinh", 2), ("phuthinh", 2), ("ductoan", 2), ("minhtoan", 2), ("xuantruong", 2),
        ("quangtruong", 2), ("vantu", 2), ("anhtu", 2), ("quangvinh", 2), ("thevinh", 2), ("phuocvinh", 2)]);

    public static readonly Weighted<string> FemaleCompound = new([
        ("ngoclinh", 3), ("thuylinh", 3), ("khanhlinh", 3), ("mylinh", 3), ("hoailinh", 2), ("dieulinh", 2),
        ("phuonglinh", 2), ("thuytrang", 3), ("huyentrang", 3), ("thutrang", 3), ("quynhtrang", 2), ("minhtrang", 2),
        ("kieutrang", 2), ("ngocmai", 3), ("thanhmai", 2), ("xuanmai", 2), ("phuongmai", 2), ("tuyetmai", 2),
        ("phuongthao", 4), ("thuthao", 3), ("ngocthao", 2), ("thanhthao", 2), ("dieuthao", 2), ("minhthu", 3),
        ("anhthu", 3), ("ngocthu", 2), ("hoaithu", 2), ("thanhthu", 2), ("thuha", 3), ("thanhha", 2), ("ngocha", 2),
        ("thuyha", 2), ("vietha", 2), ("thuhuong", 3), ("thanhhuong", 2), ("lanhuong", 2), ("quynhhuong", 2),
        ("kimngan", 3), ("thanhngan", 2), ("bichngan", 2), ("ngochuyen", 2), ("thanhhuyen", 2), ("khanhhuyen", 2),
        ("thuhuyen", 2), ("ngocyen", 2), ("haiyen", 3), ("hoangyen", 2), ("tuongvy", 3), ("thaovy", 3), ("phuongvy", 2),
        ("khanhvy", 2), ("yennhi", 3), ("uyennhi", 2), ("thaonhi", 2), ("phuongnhi", 2), ("baongoc", 3),
        ("bichngoc", 2), ("hongngoc", 2), ("minhngoc", 2), ("thanhngoc", 2), ("quynhchi", 2), ("linhchi", 3),
        ("kimchi", 2), ("hongnhung", 2), ("tuyetnhung", 2), ("camnhung", 2), ("thuyduong", 3), ("thuydung", 2),
        ("ngocanh", 4), ("lananh", 3), ("tramanh", 2), ("phuonganh", 3), ("kimanh", 2), ("minhanh", 3),
        ("quynhanh", 3), ("tuyetanh", 2), ("thuhoa", 2), ("ngochoa", 2), ("quynhhoa", 2), ("ngocdiep", 2), ("hongdiep", 2),
        ("thuydiem", 2), ("kieudiem", 2), ("ngocgiang", 2), ("huonggiang", 3), ("thugiang", 2), ("thuhang", 2), ("minhhang", 2),
        ("thuyhang", 2), ("myhanh", 2), ("hongnhanh", 1), ("thuhien", 2), ("thanhhien", 2), ("ngochien", 2), ("kimhue", 2),
        ("minhhue", 2), ("thuylan", 2), ("ngoclan", 2), ("phuonglan", 2), ("kimloan", 2), ("thanhloan", 2), ("khanhly", 2),
        ("truclinh", 2), ("thuymy", 2), ("hoaimy", 2), ("tramy", 2), ("thanhnga", 2), ("thuynga", 2), ("thanhnhan", 2),
        ("thanhnhu", 2), ("quynhnhu", 2), ("kimoanh", 2), ("hoangoanh", 2), ("thuyquynh", 2), ("ngocquynh", 2), ("thanhtam", 2),
        ("thanhthuy", 2), ("bichthuy", 2), ("ngocthuy", 2), ("ngoctram", 2), ("baotram", 2), ("bichtram", 2), ("tuyettrinh", 2),
        ("phuongtrinh", 2), ("thanhtruc", 2), ("thanhvan", 2), ("hongvan", 2), ("thanhxuan", 2), ("thuyvy", 2), ("haivy", 2)]);

    public static readonly Weighted<string> Family = new([
        ("nguyen", 38), ("tran", 11), ("le", 10), ("pham", 7), ("hoang", 5), ("huynh", 5), ("phan", 4), ("vu", 4),
        ("vo", 4), ("dang", 2), ("bui", 2), ("do", 2), ("ho", 1), ("ngo", 1), ("duong", 1), ("ly", 1), ("dinh", 1),
        ("trinh", 1)]);

    public static readonly Weighted<string> MaleMiddle = new([
        ("van", 30), ("duc", 12), ("minh", 12), ("quoc", 8), ("huu", 8), ("thanh", 10), ("xuan", 5), ("cong", 5),
        ("dinh", 5), ("gia", 4), ("hoang", 4), ("tuan", 3), ("the", 3), ("trung", 3), ("ngoc", 2)]);

    public static readonly Weighted<string> FemaleMiddle = new([
        ("thi", 35), ("ngoc", 12), ("thu", 8), ("thanh", 8), ("kim", 6), ("minh", 5), ("bich", 5), ("my", 4), ("hong", 4),
        ("phuong", 4), ("kieu", 2), ("thuy", 4), ("khanh", 3)]);

    /// <summary>The kin word said before a man's name (older brother, lad, little boy…); then before a woman's (sister, miss, little one…).</summary>
    public static readonly Weighted<string> MaleKin = new([
        ("anh", 50), ("chu", 8), ("thang", 12), ("cu", 8), ("ku", 8), ("ong", 4), ("bac", 3), ("em", 6), ("be", 6)]);

    public static readonly Weighted<string> FemaleKin = new([
        ("chi", 25), ("co", 10), ("em", 25), ("be", 30), ("nang", 5), ("nhoc", 5)]);

    /// <summary>Home nicknames, some of them doubled the way they are said.</summary>
    public static readonly Weighted<string> Nickname = new([
        ("bin", 10), ("bon", 8), ("bi", 6), ("bo", 6), ("ti", 8), ("ty", 6), ("tun", 7), ("tit", 4), ("na", 6), ("su", 5),
        ("cun", 6), ("bong", 5), ("kem", 4), ("mit", 4), ("bap", 4), ("bim", 4), ("chip", 4), ("mun", 4), ("ku", 4),
        ("cu", 3), ("bom", 4), ("bu", 3), ("mi", 4), ("mo", 3), ("nu", 3), ("pi", 3), ("pon", 3), ("sam", 3), ("xu", 3),
        ("ken", 6), ("nhim", 4), ("tom", 4), ("cua", 2), ("gau", 4), ("ech", 2), ("khi", 2), ("sushi", 2), ("kitty", 2),
        ("susu", 3), ("nana", 3), ("titi", 3), ("bibi", 3), ("bonbon", 2), ("tuntun", 2), ("mimi", 3), ("bobo", 2),
        ("xuxu", 2), ("bun", 3), ("sua", 2), ("keo", 2), ("bo", 2), ("cam", 2), ("dau", 2), ("xoai", 2), ("oc", 2),
        ("tep", 2), ("coca", 2)]);

    /// <summary>Animals a name is made of with "con" (little): gacon, meocon, heocon…</summary>
    public static readonly Weighted<string> Animal = new([
        ("ga", 8), ("meo", 8), ("heo", 8), ("vit", 5), ("tho", 5), ("chuot", 4), ("gau", 4), ("ca", 5), ("bo", 4),
        ("cop", 2), ("ech", 2), ("sau", 2)]);

    /// <summary>What a name is worn with: handsome (dz), chubby, skinny, silly… and the English the young add.</summary>
    public static readonly Weighted<string> Descriptor = new([
        ("dz", 20), ("dzai", 6), ("dep", 6), ("depzai", 4), ("xinh", 8), ("beo", 14), ("map", 8), ("coi", 8), ("lun", 4),
        ("cao", 3), ("den", 4), ("do", 3), ("ngu", 4), ("dien", 4), ("khung", 4), ("ngao", 5), ("lieu", 3), ("soai", 3),
        ("ngoan", 3), ("hien", 2), ("giau", 3), ("ngheo", 2), ("xau", 2), ("gia", 2), ("pro", 12), ("vip", 10),
        ("boy", 10), ("girl", 6), ("cute", 6), ("kute", 6), ("baby", 5), ("king", 5), ("boss", 6), ("man", 4),
        ("lady", 3), ("style", 2), ("love", 4), ("real", 2), ("sky", 3), ("vn", 6)]);

    /// <summary>Words people go by that are no name: animals, roles, the heroes of martial-arts tales, plain words.</summary>
    public static readonly Weighted<string> Word = new([
        ("camap", 6), ("cavoi", 3), ("cacon", 3), ("cachep", 2), ("gacon", 6), ("gacoi", 3), ("bogia", 2), ("bocon", 2),
        ("heocon", 4), ("heoxinh", 2), ("meoluoi", 4), ("meocon", 4), ("chuotcon", 2), ("thocon", 3), ("rongvang", 3),
        ("rongbay", 2), ("sutu", 2), ("dieuhau", 2), ("vitcon", 2), ("gaubeo", 3), ("langtu", 4), ("giangho", 4),
        ("dangian", 3), ("nongdan", 3), ("congnhan", 2), ("xeom", 2), ("bacsi", 2), ("kysu", 2), ("sinhvien", 3),
        ("hocsinh", 2), ("vodanh", 4), ("nguoila", 3), ("khachqua", 3), ("tieuthu", 2), ("congtu", 3), ("thieugia", 3),
        ("daigia", 4), ("chienbinh", 3), ("satthu", 4), ("kiemkhach", 2), ("hiepsi", 2), ("longvuong", 2),
        ("hoangtu", 3), ("congchua", 3), ("nuhoang", 2), ("quyvuong", 2), ("anhhung", 3), ("sieunhan", 3),
        ("toang", 2), ("chill", 3), ("vuive", 3), ("hanhphuc", 2), ("binhyen", 2), ("tudo", 2), ("phieubat", 2),
        ("thanhxuan", 2), ("mattroi", 2), ("mattrang", 2), ("ngoisao", 2), ("bautroi", 2), ("haitac", 3),
        ("thosan", 2), ("sieusao", 2), ("caothu", 4), ("tayto", 2), ("nhaque", 2), ("tieuquy", 2), ("thienthan", 3),
        ("acquy", 2), ("dauxanh", 1), ("traitim", 1), ("hoahong", 1), ("canhcut", 1), ("gauden", 1), ("caoden", 1),
        ("soiden", 1), ("bachho", 1), ("hacmieu", 1), ("thantien", 1), ("quaivat", 1), ("tieulong", 1), ("phuongvang", 1),
        ("chimung", 1), ("vitbau", 1), ("ongvang", 1), ("tomhum", 1), ("muctuoi", 1), ("cubu", 1), ("tieuho", 1),
        ("kimcuong", 1), ("ngoctrai", 1), ("mayman", 2), ("phuquy", 1), ("annhien", 1), ("thongthai", 1), ("chienthan", 2),
        ("baton", 1), ("datvo", 1), ("vothuat", 1), ("kiemsi", 1), ("phapsu", 1), ("cungthu", 1), ("thichkhach", 1)]);

    /// <summary>A gambler's words (card god, back to even, all in, jackpot, reading the trend…): the room's own flavour.</summary>
    public static readonly Weighted<string> Gambler = new([
        ("thanbai", 6), ("vuabai", 5), ("vuacuoc", 4), ("chuabai", 3), ("trumbai", 3), ("thancuoc", 3), ("thantai", 5),
        ("conbac", 5), ("nghienbac", 4), ("hettien", 5), ("chaytui", 5), ("vebo", 6), ("golai", 4), ("tattay", 5),
        ("allin", 5), ("nohu", 5), ("anhu", 3), ("doden", 4), ("soicau", 4), ("batcau", 3), ("theocau", 3),
        ("caubet", 3), ("lamgiau", 4), ("giaunhanh", 3), ("phattai", 4), ("phatloc", 4), ("locphat", 4), ("taiphat", 3),
        ("anlon", 4), ("cuocto", 3), ("cuoclon", 3), ("danhlon", 3), ("choilon", 3), ("xuongtien", 2), ("vetien", 3),
        ("hoivon", 3), ("taixiu", 4), ("xocdia", 3), ("baucua", 3), ("lode", 3), ("danhde", 3), ("baclon", 2),
        ("bacthu", 2), ("ancau", 2), ("chotloi", 3), ("ancuoc", 2), ("hupcau", 2), ("taitai", 2), ("xiuxiu", 2),
        ("tairoi", 2), ("xiuroi", 2), ("theotai", 2), ("theoxiu", 2)]);

    /// <summary>A gambler's word worn with a name (gamble, cards, bet, luck, fortune…).</summary>
    public static readonly Weighted<string> GamblerToken = new([
        ("bac", 6), ("bai", 5), ("cuoc", 4), ("tai", 6), ("xiu", 5), ("loc", 6), ("phat", 6), ("tien", 4), ("giau", 3),
        ("hu", 2), ("may", 2)]);

    public static readonly Weighted<string> Mood = new([
        ("yeuem", 6), ("nhoem", 5), ("yeuanh", 4), ("thuongem", 3), ("codon", 5), ("buon", 4), ("buonvl", 2),
        ("thatinh", 4), ("motminh", 3), ("emyeu", 3), ("anhyeu", 3), ("nhoanh", 3), ("yeuthuong", 2), ("buonqua", 2),
        ("thatbuon", 2), ("tamtrang", 2), ("chanroi", 2), ("hetyeu", 2), ("quenem", 2), ("thuongnho", 2),
        ("langthang", 2), ("lanhlung", 2), ("tuongtu", 2), ("mongmo", 2), ("nhonhau", 1), ("cochap", 1), ("dauthuong", 1),
        ("nguoicu", 1), ("tinhcu", 1), ("chiaxa", 1), ("matem", 1), ("timem", 1), ("doiem", 1), ("chocho", 1), ("motthoi", 1),
        ("tamsu", 1), ("khoqua", 1), ("chanqua", 1), ("metqua", 1), ("buonngu", 1), ("vuiqua", 1), ("yeudoi", 1),
        ("songkhoe", 1), ("binhthuong", 1), ("cuoilen", 1), ("nhegiang", 1), ("thichthi", 1), ("vovan", 1), ("mattroiem", 1),
        ("conhoem", 1), ("thuongnhieu", 1), ("emkhoc", 1), ("anhkhoc", 1), ("khongbuon", 1), ("hetbuon", 1)]);

    public static readonly Weighted<string> English = new([
        ("boss", 6), ("king", 6), ("queen", 3), ("lord", 3), ("pro", 5), ("vip", 5), ("lucky", 6), ("money", 4), ("rich", 3),
        ("sky", 4), ("star", 4), ("moon", 3), ("sun", 2), ("dragon", 5), ("tiger", 4), ("lion", 3), ("wolf", 4),
        ("ninja", 3), ("killer", 3), ("devil", 3), ("angel", 4), ("baby", 4), ("honey", 3), ("love", 4), ("sad", 3),
        ("alone", 3), ("noname", 4), ("gamer", 3), ("winner", 3), ("ace", 3), ("jack", 3), ("joker", 3), ("gold", 3),
        ("diamond", 2), ("black", 3), ("white", 2), ("red", 2), ("blue", 2), ("dark", 3), ("shadow", 3), ("hero", 3),
        ("smile", 2), ("happy", 3), ("crazy", 3), ("cool", 3), ("super", 2), ("master", 3), ("legend", 3), ("zero", 2),
        ("fire", 2), ("ice", 2), ("storm", 2), ("ghost", 2), ("venom", 2), ("cobra", 2), ("eagle", 2), ("falcon", 2),
        ("panther", 2), ("shark", 3), ("bear", 2), ("fox", 2), ("prince", 2), ("princess", 2), ("sniper", 2),
        ("hunter", 2), ("phoenix", 2), ("bad", 2), ("little", 2), ("big", 2)]);

    /// <summary>Two English words people really wear together (Dark Angel, Lucky Boy…).</summary>
    public static readonly Weighted<string> EnglishPair = new([
        ("darkangel", 4), ("luckyboy", 4), ("luckystar", 3), ("luckyman", 2), ("bigboss", 4), ("littlestar", 2),
        ("badboy", 5), ("goodboy", 2), ("lonewolf", 3), ("blackdragon", 2), ("redfire", 2), ("icequeen", 2),
        ("darkknight", 2), ("moneyman", 2), ("richkid", 2), ("bossbaby", 2), ("kingkong", 2), ("supermen", 2),
        ("devilboy", 2), ("angelbaby", 2), ("blacksky", 2), ("bluesky", 3), ("goldstar", 2), ("crazyboy", 2),
        ("sadboy", 3), ("happyboy", 2), ("coolboy", 2), ("bossking", 2), ("shadowking", 2), ("dragonking", 2),
        ("nightwolf", 2), ("silverfox", 2), ("redangel", 2), ("blackcat", 2), ("whitetiger", 2), ("goldenboy", 2),
        ("darkwolf", 2), ("icefire", 2), ("lonelyboy", 2), ("sweetgirl", 2), ("crazygirl", 2), ("badgirl", 2),
        ("kingboss", 2), ("smallboss", 2), ("bigdaddy", 2), ("babyshark", 2), ("redsky", 2), ("darkmoon", 2),
        ("bluemoon", 2), ("starboy", 2), ("luckygirl", 2), ("moneyboy", 2), ("richboy", 2), ("dragonfire", 2)]);

    /// <summary>Keyboard mashes, laughter and names chosen without a thought.</summary>
    public static readonly Weighted<string> Keyboard = new([
        ("qwerty", 5), ("asdasd", 4), ("asdfgh", 3), ("zxcvbn", 2), ("qweqwe", 3), ("abcabc", 3), ("abcdef", 3),
        ("abcxyz", 3), ("aaaaaa", 3), ("hihihi", 4), ("hahaha", 4), ("hehehe", 3), ("hjhjhj", 3), ("kkkkkk", 3),
        ("hhhhhh", 2), ("zzzzzz", 2), ("xxxxxx", 2), ("ahihi", 4), ("ahuhu", 2), ("huhuhu", 2), ("kakaka", 2),
        ("kekeke", 2), ("hohoho", 2), ("lalala", 2), ("khongten", 2), ("hjhj", 2), ("hihi", 3), ("haha", 3),
        ("hehe", 2), ("kaka", 2), ("keke", 2), ("hoho", 2), ("kkk", 2), ("abc", 2), ("xyz", 2), ("aaa", 2), ("hichic", 1),
        ("huhu", 1), ("hihii", 1), ("hahah", 1), ("ahaha", 1), ("hehee", 1), ("kkkk", 1), ("hjhjhj", 1), ("lolol", 1),
        ("ahuhu", 1), ("ahihii", 1), ("ehehe", 1), ("ozawa", 1), ("asdfg", 1), ("zxczxc", 1), ("abcd", 1), ("abcde", 1)]);

    /// <summary>Stars and heroes fans name themselves after (worn alone, as "fan…", or with "vn").</summary>
    public static readonly Weighted<string> Star = new([
        ("sontungmtp", 4), ("messi", 6), ("ronaldo", 6), ("neymar", 3), ("mbappe", 3), ("haaland", 2), ("jack", 3),
        ("mono", 2), ("binz", 2), ("denvau", 2), ("hieuthuhai", 2), ("lisa", 2), ("jisoo", 2), ("jennie", 2), ("rose", 2),
        ("gdragon", 2), ("jungkook", 2), ("doraemon", 3), ("nobita", 3), ("conan", 3), ("goku", 3), ("naruto", 3),
        ("luffy", 3), ("ironman", 2), ("batman", 2), ("spiderman", 2), ("kakashi", 2), ("sasuke", 2), ("thanos", 2)]);

    /// <summary>The mild crude abbreviations a room types (the old players used "cc" in 1.2% of names): never more than a word.</summary>
    public static readonly Weighted<string> Crude = new([("vl", 30), ("vcl", 15), ("cc", 20), ("dm", 15), ("clm", 10), ("vkl", 5)]);

    /// <summary>What a crude word is said about: losing, betting, being silly, bored, hurt.</summary>
    public static readonly Weighted<string> CrudeAbout = new([
        ("thua", 6), ("cuoc", 4), ("ngu", 3), ("chan", 3), ("dau", 2), ("buon", 3), ("den", 3)]);

    /// <summary>What a person adds to a name that is too short or already taken (vn, x, xx, pro…).</summary>
    public static readonly Weighted<string> Filler = new([
        ("vn", 30), ("x", 10), ("z", 8), ("xx", 10), ("zz", 6), ("kk", 6), ("pro", 8), ("vip", 8), ("dz", 8), ("kute", 4)]);
}
