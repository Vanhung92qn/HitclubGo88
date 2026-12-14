using System.Text.Json.Nodes;
using Platform.Core.Live;
using Platform.GameHost.Games.Baccarat.Live;
using Platform.GameHost.Games.Baccarat.LongBao;
using Platform.GameHost.Games.BauCua.Live;
using Platform.GameHost.Games.RongHo.Live;
using Platform.GameHost.Games.Roulette.Live;
using Platform.GameHost.Games.Sicbo.Live;
using Platform.GameHost.Games.TaiXiu.C5Jackpot;
using Platform.GameHost.Games.XocDia.C5;
using Platform.GameHost.Games.XocDia.C5Live;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// The frames the eight C5 tables' seats tell a Sunwin page when they refuse its bet or its tip, byte for byte as they were before the
/// generation-B wire (step C3 of docs/cong/THIET-KE-C5-DOI-B.md; the root lead's condition, §8.1 question 2): each refusal reason of the
/// whole enum, its words and its code — and Sicbo's notice of a voided round, the one frame of its kind. A reason added to an enum is a
/// line the record lacks: red, until its Sunwin frame is decided.
/// </summary>
public sealed class C5SunwinRefusalFramesTests
{
    [Fact]
    public void Each_c5_tables_sunwin_refusal_frames_over_every_bet_and_tip_reason_are_the_ones_it_told_before_the_generation_b_wire()
    {
        Assert.Equal(Recorded, Actual());
    }

    /// <summary>
    /// Recorded from the seats' builders before step C3 (main b1d1b5d0 with C2): the bytes the pages were told. Sicbo's voided round
    /// (not a refusal, the same frame) from its words as the seat wrote them inline before C3, in its Refunded.
    /// </summary>
    private const string Recorded = """
        320 RongHoLive bet RoundClosed: {"code":1,"message":"\u0110\u00E3 h\u1EBFt th\u1EDDi gian c\u01B0\u1EE3c"}
        320 RongHoLive bet SessionEnded: {"code":1,"message":"Phi\u00EAn \u0111\u0103ng nh\u1EADp \u0111\u00E3 k\u1EBFt th\u00FAc"}
        320 RongHoLive bet Malformed: {"code":1,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        320 RongHoLive bet UnknownGate: {"code":1,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        320 RongHoLive bet BelowLeast: {"code":1,"message":"C\u01B0\u1EE3c t\u1ED1i thi\u1EC3u 10K"}
        320 RongHoLive bet NotAUnit: {"code":1,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        320 RongHoLive bet OverGateLimit: {"code":1,"message":"B\u1EA1n kh\u00F4ng th\u1EC3 c\u01B0\u1EE3c qu\u00E1 500M m\u1ED9t c\u1EEDa"}
        320 RongHoLive bet OverRoundLimit: {"code":1,"message":"V\u01B0\u1EE3t m\u1EE9c c\u01B0\u1EE3c t\u1ED1i \u0111a c\u1EE7a v\u00E1n"}
        320 RongHoLive bet ExclusiveGate: {"code":1,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        320 RongHoLive bet InsufficientFunds: {"code":1,"message":"Kh\u00F4ng \u0111\u1EE7 s\u1ED1 d\u01B0"}
        320 bet short of coins: {"code":406}
        320 busy: {"code":417}
        320 tip short of coins: {"code":413}
        320 tip failed: {"code":412}
        321 XocDiaC5 bet RoundClosed: {"code":1,"message":"H\u1EBFt th\u1EDDi gian \u0111\u1EB7t c\u01B0\u1EE3c"}
        321 XocDiaC5 bet SessionEnded: {"code":1,"message":"Phi\u00EAn \u0111\u0103ng nh\u1EADp \u0111\u00E3 k\u1EBFt th\u00FAc"}
        321 XocDiaC5 bet Malformed: {"code":1,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        321 XocDiaC5 bet UnknownGate: {"code":1,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        321 XocDiaC5 bet BelowLeast: {"code":1,"message":"C\u01B0\u1EE3c t\u1ED1i thi\u1EC3u 10K"}
        321 XocDiaC5 bet NotAUnit: {"code":1,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        321 XocDiaC5 bet OverGateLimit: {"code":1,"message":"C\u01B0\u1EE3c t\u1ED1i \u0111a 500M/c\u1EEDa"}
        321 XocDiaC5 bet OverRoundLimit: {"code":1,"message":"V\u01B0\u1EE3t m\u1EE9c c\u01B0\u1EE3c t\u1ED1i \u0111a c\u1EE7a v\u00E1n"}
        321 XocDiaC5 bet ExclusiveGate: {"code":1,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        321 XocDiaC5 bet InsufficientFunds: {"code":1,"message":"S\u1ED1 d\u01B0 c\u1EE7a b\u1EA1n kh\u00F4ng \u0111\u1EE7"}
        321 XocDiaC5 tip Malformed: {"code":1,"message":"Qu\u00E0 t\u1EB7ng kh\u00F4ng h\u1EE3p l\u1EC7"}
        321 XocDiaC5 tip SessionEnded: {"code":1,"message":"Phi\u00EAn \u0111\u0103ng nh\u1EADp \u0111\u00E3 k\u1EBFt th\u00FAc"}
        321 XocDiaC5 tip GameClosed: {"code":1,"message":"B\u00E0n \u0111ang t\u1EA1m \u0111\u00F3ng"}
        321 XocDiaC5 tip InsufficientFunds: {"code":1,"message":"S\u1ED1 d\u01B0 c\u1EE7a b\u1EA1n kh\u00F4ng \u0111\u1EE7"}
        321 XocDiaC5 busy: {"code":1,"message":"H\u1EC7 th\u1ED1ng b\u1EADn, vui l\u00F2ng th\u1EED l\u1EA1i"}
        322 SicboLive bet RoundClosed: {"code":406,"message":"H\u1EBFt th\u1EDDi gian c\u01B0\u1EE3c!"}
        322 SicboLive bet SessionEnded: {"code":406,"message":"Phi\u00EAn \u0111\u0103ng nh\u1EADp \u0111\u00E3 h\u1EBFt, vui l\u00F2ng v\u00E0o l\u1EA1i!"}
        322 SicboLive bet Malformed: {"code":406,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        322 SicboLive bet UnknownGate: {"code":406,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        322 SicboLive bet BelowLeast: {"code":406,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        322 SicboLive bet NotAUnit: {"code":406,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        322 SicboLive bet OverGateLimit: {"code":406,"message":"B\u1EA1n kh\u00F4ng th\u1EC3 c\u01B0\u1EE3c qu\u00E1 500M m\u1ED9t c\u1EEDa!"}
        322 SicboLive bet OverRoundLimit: {"code":406,"message":"V\u01B0\u1EE3t m\u1EE9c c\u01B0\u1EE3c t\u1ED1i \u0111a c\u1EE7a v\u00E1n!"}
        322 SicboLive bet ExclusiveGate: {"code":406,"message":"Kh\u00F4ng th\u1EC3 c\u01B0\u1EE3c hai c\u1EEDa \u0111\u1ED1i nhau trong m\u1ED9t v\u00E1n!"}
        322 SicboLive bet InsufficientFunds: {"code":406,"message":"S\u1ED1 d\u01B0 kh\u00F4ng \u0111\u1EE7 \u0111\u1EC3 \u0111\u1EB7t c\u01B0\u1EE3c!"}
        322 SicboLive tip Malformed: {"code":406,"message":"Tip kh\u00F4ng h\u1EE3p l\u1EC7"}
        322 SicboLive tip SessionEnded: {"code":406,"message":"Phi\u00EAn \u0111\u0103ng nh\u1EADp \u0111\u00E3 h\u1EBFt, vui l\u00F2ng v\u00E0o l\u1EA1i!"}
        322 SicboLive tip GameClosed: {"code":406,"message":"B\u00E0n \u0111ang \u0111\u00F3ng!"}
        322 SicboLive tip InsufficientFunds: {"code":406,"message":"S\u1ED1 d\u01B0 kh\u00F4ng \u0111\u1EE7 \u0111\u1EC3 tip!"}
        322 SicboLive busy: {"code":406,"message":"H\u1EC7 th\u1ED1ng \u0111ang b\u1EADn, vui l\u00F2ng th\u1EED l\u1EA1i!"}
        322 tip busy: {"code":406,"message":"\u0110ang x\u1EED l\u00FD tip tr\u01B0\u1EDBc, vui l\u00F2ng th\u1EED l\u1EA1i!"}
        322 round voided 7: {"code":406,"message":"V\u00E1n #7 \u0111\u00E3 b\u1ECB hu\u1EF7, ti\u1EC1n c\u01B0\u1EE3c \u0111\u00E3 \u0111\u01B0\u1EE3c ho\u00E0n"}
        322 round voided 0: {"code":406,"message":"V\u00E1n \u0111\u00E3 b\u1ECB hu\u1EF7, ti\u1EC1n c\u01B0\u1EE3c \u0111\u00E3 \u0111\u01B0\u1EE3c ho\u00E0n"}
        323 BauCuaLive bet RoundClosed: {"code":1,"message":"H\u1EBFt th\u1EDDi gian \u0111\u1EB7t c\u01B0\u1EE3c"}
        323 BauCuaLive bet SessionEnded: {"code":1,"message":"Phi\u00EAn \u0111\u0103ng nh\u1EADp \u0111\u00E3 k\u1EBFt th\u00FAc"}
        323 BauCuaLive bet Malformed: {"code":1,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        323 BauCuaLive bet UnknownGate: {"code":1,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        323 BauCuaLive bet BelowLeast: {"code":1,"message":"C\u01B0\u1EE3c t\u1ED1i thi\u1EC3u 10K"}
        323 BauCuaLive bet NotAUnit: {"code":1,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        323 BauCuaLive bet OverGateLimit: {"code":1,"message":"C\u01B0\u1EE3c t\u1ED1i \u0111a 500M/c\u1EEDa"}
        323 BauCuaLive bet OverRoundLimit: {"code":1,"message":"V\u01B0\u1EE3t m\u1EE9c c\u01B0\u1EE3c t\u1ED1i \u0111a c\u1EE7a v\u00E1n"}
        323 BauCuaLive bet ExclusiveGate: {"code":1,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        323 BauCuaLive bet InsufficientFunds: {"code":1,"message":"S\u1ED1 d\u01B0 c\u1EE7a b\u1EA1n kh\u00F4ng \u0111\u1EE7"}
        323 BauCuaLive tip Malformed: {"code":1,"message":"Qu\u00E0 t\u1EB7ng kh\u00F4ng h\u1EE3p l\u1EC7"}
        323 BauCuaLive tip SessionEnded: {"code":1,"message":"Phi\u00EAn \u0111\u0103ng nh\u1EADp \u0111\u00E3 k\u1EBFt th\u00FAc"}
        323 BauCuaLive tip GameClosed: {"code":1,"message":"B\u00E0n \u0111ang t\u1EA1m \u0111\u00F3ng"}
        323 BauCuaLive tip InsufficientFunds: {"code":1,"message":"S\u1ED1 d\u01B0 c\u1EE7a b\u1EA1n kh\u00F4ng \u0111\u1EE7"}
        323 BauCuaLive busy: {"code":1,"message":"H\u1EC7 th\u1ED1ng b\u1EADn, vui l\u00F2ng th\u1EED l\u1EA1i"}
        324 BaccaratLive bet RoundClosed: {"code":406,"message":"H\u1EBFt th\u1EDDi gian c\u01B0\u1EE3c!"}
        324 BaccaratLive bet SessionEnded: {"code":406,"message":"Phi\u00EAn \u0111\u0103ng nh\u1EADp \u0111\u00E3 k\u1EBFt th\u00FAc"}
        324 BaccaratLive bet Malformed: {"code":406,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        324 BaccaratLive bet UnknownGate: {"code":406,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        324 BaccaratLive bet BelowLeast: {"code":406,"message":"C\u01B0\u1EE3c t\u1ED1i thi\u1EC3u 10K"}
        324 BaccaratLive bet NotAUnit: {"code":406,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        324 BaccaratLive bet OverGateLimit: {"code":406,"message":"B\u1EA1n kh\u00F4ng th\u1EC3 c\u01B0\u1EE3c qu\u00E1 500M m\u1ED9t c\u1EEDa!"}
        324 BaccaratLive bet OverRoundLimit: {"code":406,"message":"V\u01B0\u1EE3t m\u1EE9c c\u01B0\u1EE3c t\u1ED1i \u0111a c\u1EE7a v\u00E1n"}
        324 BaccaratLive bet ExclusiveGate: {"code":406,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        324 BaccaratLive bet InsufficientFunds: {"code":406,"message":"S\u1ED1 d\u01B0 kh\u00F4ng \u0111\u1EE7 \u0111\u1EC3 \u0111\u1EB7t c\u01B0\u1EE3c!"}
        324 BaccaratLive tip Malformed: {"code":406,"message":"Qu\u00E0 t\u1EB7ng kh\u00F4ng h\u1EE3p l\u1EC7"}
        324 BaccaratLive tip SessionEnded: {"code":406,"message":"Phi\u00EAn \u0111\u0103ng nh\u1EADp \u0111\u00E3 k\u1EBFt th\u00FAc"}
        324 BaccaratLive tip GameClosed: {"code":406,"message":"B\u00E0n \u0111ang t\u1EA1m \u0111\u00F3ng"}
        324 BaccaratLive tip InsufficientFunds: {"code":406,"message":"S\u1ED1 d\u01B0 kh\u00F4ng \u0111\u1EE7 \u0111\u1EC3 tip!"}
        324 BaccaratLive busy: {"code":406,"message":"H\u1EC7 th\u1ED1ng b\u1EADn, vui l\u00F2ng th\u1EED l\u1EA1i"}
        327 TaiXiuC5Jackpot bet RoundClosed: {"code":1,"message":"\u0110\u00E3 h\u1EBFt th\u1EDDi gian c\u01B0\u1EE3c"}
        327 TaiXiuC5Jackpot bet SessionEnded: {"code":1,"message":"Phi\u00EAn \u0111\u0103ng nh\u1EADp \u0111\u00E3 k\u1EBFt th\u00FAc"}
        327 TaiXiuC5Jackpot bet Malformed: {"code":1,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        327 TaiXiuC5Jackpot bet UnknownGate: {"code":1,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        327 TaiXiuC5Jackpot bet BelowLeast: {"code":1,"message":"C\u01B0\u1EE3c t\u1ED1i thi\u1EC3u 10K"}
        327 TaiXiuC5Jackpot bet NotAUnit: {"code":1,"message":"C\u01B0\u1EE3c ph\u1EA3i l\u00E0 b\u1ED9i s\u1ED1 c\u1EE7a 10K"}
        327 TaiXiuC5Jackpot bet OverGateLimit: {"code":1,"message":"B\u1EA1n kh\u00F4ng th\u1EC3 c\u01B0\u1EE3c qu\u00E1 500M m\u1ED9t c\u1EEDa"}
        327 TaiXiuC5Jackpot bet OverRoundLimit: {"code":1,"message":"V\u01B0\u1EE3t m\u1EE9c c\u01B0\u1EE3c t\u1ED1i \u0111a c\u1EE7a v\u00E1n"}
        327 TaiXiuC5Jackpot bet ExclusiveGate: {"code":1,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        327 TaiXiuC5Jackpot bet InsufficientFunds: {"code":1,"message":"Kh\u00F4ng \u0111\u1EE7 s\u1ED1 d\u01B0"}
        327 TaiXiuC5Jackpot tip Malformed: {"code":1,"message":"Qu\u00E0 t\u1EB7ng kh\u00F4ng h\u1EE3p l\u1EC7"}
        327 TaiXiuC5Jackpot tip SessionEnded: {"code":1,"message":"Phi\u00EAn \u0111\u0103ng nh\u1EADp \u0111\u00E3 k\u1EBFt th\u00FAc"}
        327 TaiXiuC5Jackpot tip GameClosed: {"code":1,"message":"B\u00E0n \u0111ang t\u1EA1m \u0111\u00F3ng"}
        327 TaiXiuC5Jackpot tip InsufficientFunds: {"code":1,"message":"Kh\u00F4ng \u0111\u1EE7 s\u1ED1 d\u01B0"}
        327 bet short of coins: {"code":406}
        327 tip short of coins: {"code":413}
        327 busy: {"code":417}
        328 BaccaratLongBao bet RoundClosed: {"code":406,"message":"H\u1EBFt th\u1EDDi gian c\u01B0\u1EE3c!"}
        328 BaccaratLongBao bet SessionEnded: {"code":406,"message":"Phi\u00EAn \u0111\u0103ng nh\u1EADp \u0111\u00E3 k\u1EBFt th\u00FAc"}
        328 BaccaratLongBao bet Malformed: {"code":406,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        328 BaccaratLongBao bet UnknownGate: {"code":406,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        328 BaccaratLongBao bet BelowLeast: {"code":406,"message":"C\u01B0\u1EE3c t\u1ED1i thi\u1EC3u 10K"}
        328 BaccaratLongBao bet NotAUnit: {"code":406,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        328 BaccaratLongBao bet OverGateLimit: {"code":406,"message":"B\u1EA1n kh\u00F4ng th\u1EC3 c\u01B0\u1EE3c qu\u00E1 500M m\u1ED9t c\u1EEDa!"}
        328 BaccaratLongBao bet OverRoundLimit: {"code":406,"message":"V\u01B0\u1EE3t m\u1EE9c c\u01B0\u1EE3c t\u1ED1i \u0111a c\u1EE7a v\u00E1n"}
        328 BaccaratLongBao bet ExclusiveGate: {"code":406,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        328 BaccaratLongBao bet InsufficientFunds: {"code":406,"message":"S\u1ED1 d\u01B0 kh\u00F4ng \u0111\u1EE7 \u0111\u1EC3 \u0111\u1EB7t c\u01B0\u1EE3c!"}
        328 BaccaratLongBao tip Malformed: {"code":406,"message":"Qu\u00E0 t\u1EB7ng kh\u00F4ng h\u1EE3p l\u1EC7"}
        328 BaccaratLongBao tip SessionEnded: {"code":406,"message":"Phi\u00EAn \u0111\u0103ng nh\u1EADp \u0111\u00E3 k\u1EBFt th\u00FAc"}
        328 BaccaratLongBao tip GameClosed: {"code":406,"message":"B\u00E0n \u0111ang t\u1EA1m \u0111\u00F3ng"}
        328 BaccaratLongBao tip InsufficientFunds: {"code":406,"message":"S\u1ED1 d\u01B0 kh\u00F4ng \u0111\u1EE7 \u0111\u1EC3 tip!"}
        328 BaccaratLongBao busy: {"code":406,"message":"H\u1EC7 th\u1ED1ng b\u1EADn, vui l\u00F2ng th\u1EED l\u1EA1i"}
        435 RouletteLive bet RoundClosed: {"code":1,"message":"H\u1EBFt th\u1EDDi gian \u0111\u1EB7t c\u01B0\u1EE3c"}
        435 RouletteLive bet SessionEnded: {"code":1,"message":"Phi\u00EAn \u0111\u0103ng nh\u1EADp \u0111\u00E3 k\u1EBFt th\u00FAc"}
        435 RouletteLive bet Malformed: {"code":1,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        435 RouletteLive bet UnknownGate: {"code":1,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        435 RouletteLive bet BelowLeast: {"code":1,"message":"C\u01B0\u1EE3c t\u1ED1i thi\u1EC3u 10K"}
        435 RouletteLive bet NotAUnit: {"code":1,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        435 RouletteLive bet OverGateLimit: {"code":1,"message":"C\u01B0\u1EE3c t\u1ED1i \u0111a 500M/c\u1EEDa"}
        435 RouletteLive bet OverRoundLimit: {"code":1,"message":"V\u01B0\u1EE3t m\u1EE9c c\u01B0\u1EE3c t\u1ED1i \u0111a c\u1EE7a v\u00E1n"}
        435 RouletteLive bet ExclusiveGate: {"code":1,"message":"C\u01B0\u1EE3c kh\u00F4ng h\u1EE3p l\u1EC7"}
        435 RouletteLive bet InsufficientFunds: {"code":1,"message":"S\u1ED1 d\u01B0 c\u1EE7a b\u1EA1n kh\u00F4ng \u0111\u1EE7"}
        435 RouletteLive tip Malformed: {"code":1,"message":"Qu\u00E0 t\u1EB7ng kh\u00F4ng h\u1EE3p l\u1EC7"}
        435 RouletteLive tip SessionEnded: {"code":1,"message":"Phi\u00EAn \u0111\u0103ng nh\u1EADp \u0111\u00E3 k\u1EBFt th\u00FAc"}
        435 RouletteLive tip GameClosed: {"code":1,"message":"B\u00E0n \u0111ang t\u1EA1m \u0111\u00F3ng"}
        435 RouletteLive tip InsufficientFunds: {"code":1,"message":"S\u1ED1 d\u01B0 c\u1EE7a b\u1EA1n kh\u00F4ng \u0111\u1EE7"}
        435 RouletteLive busy: {"code":1,"message":"H\u1EC7 th\u1ED1ng b\u1EADn, vui l\u00F2ng th\u1EED l\u1EA1i"}
        435 bet limit: {"code":407,"message":"Bet limit reached"}
        """;

    /// <summary>
    /// Each table's Sunwin refusal frames, as its seat builds them: its words for every bet reason and every tip reason in its refusal frame,
    /// the busy desk's, and the frames of their own a table tells for some (Rồng Hổ's and Tài Xỉu JP's short of coins and busy, Rồng Hổ's
    /// failed tip, Roulette's count of numbers), and Sicbo's voided round, with its number and without.
    /// </summary>
    private static string Actual() => string.Join(
        "\n",
        Table("320 RongHoLive", RongHoLiveFrames.Error, RongHoLiveSeat.RefusalWords, null, null),
        "320 bet short of coins: " + RongHoLiveFrames.BetInsufficientBalance().ToJsonString(),
        "320 busy: " + RongHoLiveFrames.NoMessageReceived().ToJsonString(),
        "320 tip short of coins: " + RongHoLiveFrames.TipInsufficientBalance().ToJsonString(),
        "320 tip failed: " + RongHoLiveFrames.TipTransactionFailed().ToJsonString(),
        Table("321 XocDiaC5", XocDiaC5Frames.Error, XocDiaC5Seat<XocDiaC5Live>.RefusalWords, XocDiaC5Seat<XocDiaC5Live>.TipRefusalWords, "Hệ thống bận, vui lòng thử lại"),
        Table("322 SicboLive", SicboLiveFrames.Error, SicboLiveSeat.RefusalWords, SicboLiveSeat.TipRefusalWords, SicboLiveSeat.BusyWords),
        "322 tip busy: " + SicboLiveFrames.Error("Đang xử lý tip trước, vui lòng thử lại!").ToJsonString(),
        "322 round voided 7: " + SicboLiveFrames.Error(SicboLiveSeat.VoidedWords(7)).ToJsonString(),
        "322 round voided 0: " + SicboLiveFrames.Error(SicboLiveSeat.VoidedWords(0)).ToJsonString(),
        Table("323 BauCuaLive", BauCuaLiveFrames.Error, BauCuaLiveSeat.RefusalWords, BauCuaLiveSeat.TipRefusalWords, "Hệ thống bận, vui lòng thử lại"),
        Table("324 BaccaratLive", BaccaratLiveFrames.Refused, BaccaratLiveSeat.RefusalWords, BaccaratLiveSeat.TipRefusalWords, BaccaratLiveSeat.Busy),
        Table("327 TaiXiuC5Jackpot", TaiXiuC5JackpotFrames.Error, TaiXiuC5JackpotSeat.RefusalWords, TaiXiuC5JackpotSeat.TipRefusalWords, null),
        "327 bet short of coins: " + TaiXiuC5JackpotFrames.Code(TaiXiuC5JackpotWire.BetInsufficientBalance).ToJsonString(),
        "327 tip short of coins: " + TaiXiuC5JackpotFrames.Code(TaiXiuC5JackpotWire.TipInsufficientBalance).ToJsonString(),
        "327 busy: " + TaiXiuC5JackpotFrames.Code(TaiXiuC5JackpotWire.NoMessageReceived).ToJsonString(),
        Table("328 BaccaratLongBao", BaccaratLongBaoFrames.Refused, BaccaratLiveSeat.RefusalWords, BaccaratLiveSeat.TipRefusalWords, BaccaratLiveSeat.Busy),
        Table("435 RouletteLive", RouletteLiveFrames.Error, RouletteLiveSeat.RefusalWords, RouletteLiveSeat.TipRefusalWords, "Hệ thống bận, vui lòng thử lại"),
        "435 bet limit: " + RouletteLiveFrames.BetLimitReached().ToJsonString());

    private static string Table(
        string table, Func<string, JsonObject> frame, Func<LiveBetRefusal, string> bet, Func<LiveTipRefusal, string>? tip, string? busy)
    {
        var lines = Enum.GetValues<LiveBetRefusal>().Select(reason => $"{table} bet {reason}: {frame(bet(reason)).ToJsonString()}").ToList();
        if (tip is not null)
        {
            lines.AddRange(Enum.GetValues<LiveTipRefusal>().Select(reason => $"{table} tip {reason}: {frame(tip(reason)).ToJsonString()}"));
        }

        if (busy is not null)
        {
            lines.Add($"{table} busy: {frame(busy).ToJsonString()}");
        }

        return string.Join("\n", lines);
    }
}
