using System.Text.Json.Serialization;

namespace Platform.Api.Dialects.SimmsJson;

// The generation-B clients' REST, spelled as the client reads it (docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.7). Every wire name is an
// explicit [JsonPropertyName]: a naming policy would silently respell them. [H] = the patched Hitclub client's assets/scripts/.

/// <summary>
/// A login or sign-up body ([H] T619/PopupDangNhap.ts, PopupDangKy.ts): only what the server reads. <c>token</c> here is the CAPTCHA's
/// token (not the reply's), <c>captcha</c> what the player typed. <c>otp_code</c> is the authenticator's six digits, sent only on the
/// login the client repeats after code 271 (requestLogin2:414-416). Everything else the client sends — <c>fg</c>, <c>time</c>,
/// <c>sign</c>, <c>otp_type</c>, <c>fullname</c>, <c>avatar</c>, <c>os</c>… — is not read.
/// </summary>
internal sealed record SimmsJsonForm(
    [property: JsonPropertyName("username")] string? Username,
    [property: JsonPropertyName("password")] string? Password,
    [property: JsonPropertyName("token")] string? Token,
    [property: JsonPropertyName("captcha")] string? Captcha,
    [property: JsonPropertyName("aff_id")] string? AffId,
    [property: JsonPropertyName("otp_code")] string? OtpCode = null);

/// <summary>A reply without data: every error of login and sign-up (PopupDangKy takes any <c>data</c> for a success), logout.</summary>
internal sealed record StatusReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message);

/// <summary>
/// A login that owes an authenticator code ([H] T619/PopupDangNhap.ts:562-583): code 271, and <c>type</c> at the TOP level — the client
/// switches on it to pick which popup asks ("TOTP" ⇒ the six-digit one). No <c>data</c>: an error of login never carries one (§2.7), and
/// the client reads <c>o.data</c> only when it is there (:565-567).
/// </summary>
internal sealed record OtpChallengeReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("type")] string Type);

/// <summary>[H] PopupDangNhap: code 400 with <c>auth: 1</c> shows the captcha box.</summary>
internal sealed record CaptchaRequiredReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("auth")] int Auth);

/// <summary>Login, sign-up and a live session check: <c>data</c> is an array, the client reads <c>data[0]</c>.</summary>
internal sealed record SessionReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<SessionData> Data);

/// <param name="SessionId">The login's refresh token: <c>X-TOKEN</c> of every later REST call, <c>?token=</c> of the session check.</param>
/// <param name="Token">A socket signature: the <c>accessToken</c> of the card socket's login frame.</param>
/// <param name="Token2">The login's socket handle: the subprotocol <c>["jwt", token2]</c>.</param>
/// <param name="Username">The name that signs in.</param>
/// <param name="Fullname">The display name.</param>
/// <param name="Avatar">
/// The frame the player is drawn with ("Avatar0".."Avatar59", <c>AvatarNames</c>): the one it picked, else the one its id gives. Always
/// there: without it the page keeps "Avatar0", and the player would wear one face in the lobby and another at every table.
/// </param>
/// <param name="Phone">
/// The number the account activated (package 3b), in the local form <c>0987654321</c>: the account popup stars all but its first five
/// characters ([H] T627/PopupUserInfo.ts:122-129). Left out for an account with none — every reader guards the key ([H] T592/
/// LoadingScene.ts:461, T606/GamePlayManager.ts:487, T643/WSCardGameHandle.ts:161), and <c>GamePlayManager.phoneNumber</c> stays "".
/// </param>
/// <param name="Otps">
/// The authenticators the player has registered, each <c>{type, enable}</c> — only <c>"TOTP"</c> is served. The security tab lives on this:
/// the client clears every flag and then reads this array ([H] T592/LoadingScene.ts:429-444, T619/PopupDangNhap.ts:610-623; [G] T592/
/// LoadingScene.ts:416-431, T619/PopupDangNhap.ts:610-623). Left out for a player with none, which those loops read as none.
/// </param>
/// <param name="AllowLogin">
/// <c>allow_login</c> and the three below: the switches of the registered authenticator, read into <c>OTPInfo</c> straight from
/// <c>data[0]</c> ([H] T606/GameConfigManager.ts:515-528, [G] :515-528) and shown as the tab's check marks (UserSecurityOTPActive.
/// updateSetting). Left out with the array: the client's own defaults are then all off.
/// </param>
internal sealed record SessionData(
    [property: JsonPropertyName("session_id")] string SessionId,
    [property: JsonPropertyName("token")] string Token,
    [property: JsonPropertyName("token2")] string Token2,
    [property: JsonPropertyName("username")] string Username,
    [property: JsonPropertyName("fullname")] string Fullname,
    [property: JsonPropertyName("avatar")] string Avatar,
    [property: JsonPropertyName("phone"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Phone = null,
    [property: JsonPropertyName("otps"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<OtpTypeState>? Otps = null,
    [property: JsonPropertyName("allow_login"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? AllowLogin = null,
    [property: JsonPropertyName("allow_login_other_device"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? AllowLoginOtherDevice = null,
    [property: JsonPropertyName("allow_withdraw"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? AllowWithdraw = null,
    [property: JsonPropertyName("allow_withdraw_safe"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? AllowWithdrawSafe = null);

/// <summary>
/// The body of both phone commands ([H] T613/PopupActivePhone.ts:211-215 and :238-243): <c>{phone, app_id, fg_id}</c>, and
/// <c>code</c> with them on the second. <c>app_id</c> and <c>fg_id</c> are the client's own and are not read here (§2.7).
/// </summary>
internal sealed record PhoneOtpForm(
    [property: JsonPropertyName("phone")] string? Phone,
    [property: JsonPropertyName("code")] string? Code = null);

/// <summary>
/// What the phone popup reads — <c>{success, msg}</c>, not this dialect's <c>{status, code, message}</c>: it branches on
/// <c>success</c> and toasts <c>msg</c> on every refusal ([H] T613/PopupActivePhone.ts:219-231, :249-260). Both keys are always
/// written, a failure of the host included. <c>url</c> comes with them only when the code is coming through the players' Telegram
/// bot (V824): the popup's MỞ TELEGRAM opens it, and a client without that button ignores the key.
/// </summary>
internal sealed record PhoneOtpReply(
    [property: JsonPropertyName("success")] bool Success,
    [property: JsonPropertyName("msg")] string Msg,
    [property: JsonPropertyName("url"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Url = null);

/// <summary>
/// One entry of <c>otps</c>: the kind of authenticator and whether it is on. <c>type</c> is the client's own spelling,
/// <c>OTP.E_AUTHENTICATOR = "TOTP"</c> ([H] T642/GetOTPButton.ts:13, [G] T641/GetOTPButton.ts:14); "TELEGRAM" and "SMS" are kinds this
/// server does not serve.
/// </summary>
internal sealed record OtpTypeState(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("enable")] bool Enable);

/// <summary>
/// The profile popup's one command, <c>user.update_info_url</c> (SimmsJsonRest.Account.cs): only what the server reads. <c>avatar</c> is a
/// frame of the picker's atlas ([H] T626/IconAvarta.ts:23-26); <c>password</c>/<c>old_password</c> with the captcha's <c>token</c> and the
/// typed <c>captcha</c> are a change of password (T615/PopupChangePassword.ts:156-162). The <c>fullname</c> that popup sends along is the
/// display name it already has, and is not read; <c>otp_code</c> stands where <c>captcha</c> does for a player with an OTP app bound.
/// </summary>
internal sealed record AccountUpdateForm(
    [property: JsonPropertyName("avatar")] string? Avatar,
    [property: JsonPropertyName("password")] string? Password,
    [property: JsonPropertyName("old_password")] string? OldPassword,
    [property: JsonPropertyName("token")] string? Token,
    [property: JsonPropertyName("captcha")] string? Captcha);

/// <summary>A picked avatar ([H] T626/IconAvarta.ts:32-34 reads <c>data[0].avatar</c> and redraws every face of the page).</summary>
internal sealed record AvatarReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<AvatarData> Data);

/// <param name="Avatar">The frame stored, spelled back: "Avatar0".."Avatar59".</param>
internal sealed record AvatarData([property: JsonPropertyName("avatar")] string Avatar);

/// <summary>A changed password ([H] T615/PopupChangePassword.ts:180-192 reads <c>data[0].password_level</c>, unguarded).</summary>
internal sealed record PasswordReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<PasswordData> Data);

/// <param name="PasswordLevel">How strong the new password counts as: 2, since 1 is the value the popup will not close on.</param>
internal sealed record PasswordData([property: JsonPropertyName("password_level")] int PasswordLevel);

/// <summary>An ended or locked session: the empty <c>data</c> sends the client to its login screen, or signs the player out.</summary>
internal sealed record VerifyRefusedReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<SessionData> Data);

/// <summary>[H] T024/CaptchaManager.requestNewCaptcha reads <c>auth</c> (1: a captcha is needed) and <c>c</c>.</summary>
internal sealed record CaptchaReply(
    [property: JsonPropertyName("auth")] int Auth,
    [property: JsonPropertyName("c")] CaptchaImage C);

/// <param name="Color">Kept by the client, read nowhere in either client: always 0, as the colour is named in <paramref name="Message"/>.</param>
/// <param name="Token">The captcha's token, sent back with the answer.</param>
/// <param name="B64">The PNG, base64.</param>
/// <param name="Message">
/// The label above the image (T024/Captcha.ts showMessage), straight from the puzzle: "Nhập các ký tự bên dưới", or the colour kind's
/// "Hãy nhập các ký tự màu …". The three popups that show a captcha all wire the label: sign-up (PopupDangKy.prefab), change of
/// password, and the login — which opens PopupDangNhapPublic.prefab, not PopupDangNhap.prefab ([H] T642/CommonPrefabsManager.ts:1162-1164,
/// [G] T641/:1093-1095; the latter prefab is instantiated nowhere).
/// </param>
internal sealed record CaptchaImage(
    [property: JsonPropertyName("color")] int Color,
    [property: JsonPropertyName("token")] string Token,
    [property: JsonPropertyName("b64")] string B64,
    [property: JsonPropertyName("message")] string Message);

/// <summary>[H] T592/LoadingScene.loginWithToken reads <c>data[0].extra_balance</c>; T627/PopupUserInfo.ts:367-368 both balances.</summary>
internal sealed record SafeReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<SafeBalances> Data);

/// <summary>A move of the safe ([H] T609/PopUpKetSat.ts:226-230: "OK" and <c>data[0]</c>, then both balances as they come).</summary>
internal sealed record SafeTransferReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<SafeBalances> Data);

/// <param name="MainBalance">The coins in the player's main account (the ledger's).</param>
/// <param name="ExtraBalance">The coins in its safe.</param>
internal sealed record SafeBalances(
    [property: JsonPropertyName("main_balance")] long MainBalance,
    [property: JsonPropertyName("extra_balance")] long ExtraBalance);

/// <summary>
/// A move of the safe as [H] T609/PopUpKetSat.ts:208-218 sends it: only what the server reads. <c>amount</c> is a whole JSON number the
/// client rounded; <c>type</c> is "DEPOSIT" or "WITHDRAW". <c>otp_code</c>, <c>isverifydevicewithdraw</c>, <c>os</c>, <c>device</c>,
/// <c>fg</c> and <c>browser</c> are not read.
/// </summary>
internal sealed record SafeTransferForm(
    [property: JsonPropertyName("amount")] long? Amount,
    [property: JsonPropertyName("type")] string? Type);

/// <summary>
/// The QR of a pending authenticator ([H] T627/LayerUserSecurityEAuthen.ts:141-147, [G] T626/…:147-153 read <c>data[0]</c> whenever
/// <c>code</c> is 200, unguarded): ONE string, the <c>data:image/png;base64,…</c> the client hands to an <c>Image</c>.
/// </summary>
internal sealed record TotpQrReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<string> Data);

/// <summary>
/// Every answer of the security tab that carries the switches: registering ([H] LayerUserSecurityEAuthen:106-114 takes <c>data[0]</c> for
/// <c>OTPInfo</c>) and the settings ([H] T628/UserSecurityOTPActive.ts:84-89, which reads <c>data[0]</c> when <c>status</c> is "OK"). The
/// list is empty when no authenticator stands — an unbind, or a refusal: both popups guard the entry, and neither reads <c>data</c>
/// unless it is there.
/// </summary>
internal sealed record OtpStateReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<OtpSwitches> Data);

/// <summary>
/// The switches as <c>GameConfigManager.updateOTPInfo</c> reads them ([H] T606/GameConfigManager.ts:515-528): the same four keys the
/// login and the session check carry in <c>data[0]</c>.
/// </summary>
internal sealed record OtpSwitches(
    [property: JsonPropertyName("allow_login")] bool AllowLogin,
    [property: JsonPropertyName("allow_login_other_device")] bool AllowLoginOtherDevice,
    [property: JsonPropertyName("allow_withdraw")] bool AllowWithdraw,
    [property: JsonPropertyName("allow_withdraw_safe")] bool AllowWithdrawSafe);

/// <summary>
/// Registering an authenticator ([H] LayerUserSecurityEAuthen:101-105): the kind — "TOTP", the only one served — and a code from the app
/// that scanned the QR. <c>fg_id</c> is sent along and not read.
/// </summary>
internal sealed record TotpRegisterForm(
    [property: JsonPropertyName("type")] string? Type,
    [property: JsonPropertyName("otp_code")] string? OtpCode);

/// <summary>An unbind ([H] LayerUserSecurityEAuthen:60-62): a code from the authenticator being taken away, and nothing else.</summary>
internal sealed record TotpCodeForm(
    [property: JsonPropertyName("otp_code")] string? OtpCode);

/// <summary>
/// The security tab's switches as it sends them ([H] T628/UserSecurityOTPActive.ts:141-171, [G] T627/…:141-171): <c>login_action</c> one
/// of "ALLOW_LOGIN", "ALLOW_LOGIN_OTHER_DEVICE", "DISABLE_LOGIN_OTP"; <c>withdraw_actions</c> the two numbered switches; <c>otp_code</c> a
/// code from the registered authenticator. <c>otp_type</c>, <c>fg_id</c> and <c>browser</c> are sent along and not read.
/// </summary>
internal sealed record OtpSettingForm(
    [property: JsonPropertyName("login_action")] string? LoginAction,
    [property: JsonPropertyName("otp_code")] string? OtpCode,
    [property: JsonPropertyName("withdraw_actions")] IReadOnlyList<OtpWithdrawAction>? WithdrawActions);

/// <param name="Type">99 a cashier withdrawal, 101 taking coins out of the safe (UserSecurityOTPActive.generateData).</param>
/// <param name="IsEnable">Whether a code is asked for it.</param>
internal sealed record OtpWithdrawAction(
    [property: JsonPropertyName("type")] int Type,
    [property: JsonPropertyName("is_enable")] bool IsEnable);

/// <summary>
/// [H] T075/SlotLSCView.reloadWithData: <c>data</c>, a page of rows, and <c>total</c>, every row there is (the page count). Pha 3, C7a.
/// </summary>
internal sealed record BetHistoryReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<BetHistoryRow> Data,
    [property: JsonPropertyName("total")] long Total);

/// <summary>A row: the client copies every key of <c>_source</c> into its cell's data, and <c>result</c> beside them (Tài Xỉu's dice).</summary>
internal sealed record BetHistoryRow(
    [property: JsonPropertyName("_source")] BetHistorySource Source,
    [property: JsonPropertyName("result"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BetHistoryDice? Result);

/// <param name="Id">The session (Tài Xỉu's sid, Trên Dưới's session) or the spin: the cell's "#".</param>
/// <param name="CreatedTimeTs">Epoch milliseconds: the cells read it with <c>new Date(x)</c>.</param>
/// <param name="GameStake">What the row staked: what left the wallet.</param>
/// <param name="GameWinlost">The net: what the row gave back, less its stake.</param>
/// <param name="GameYourBet">Tài Xỉu: text, empty on a row with dice; the slots: a JSON string <c>{"symbols":[…]}</c>, parsed unguarded; Trên Dưới: none.</param>
/// <param name="GameTicketStatus">Win, Lose, Draw; Running for a session still open; a C5 Sicbo row refunded, Cancel.</param>
/// <param name="CurrentResult">
/// The C5 tables only (docs/cong/THIET-KE-C5-DOI-B.md §2.9): a JSON string of the round's result the cells parse
/// (T066/C5*BetHistoryItem.ts); none elsewhere, so no other game's row changes by a byte.
/// </param>
/// <param name="GameId">The C5 tables only: the page's id (<c>lctp_*</c>), what the all-games history dispatches on (T625/LSCAllItem.ts:184-191).</param>
internal sealed record BetHistorySource(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("created_time_ts")] long CreatedTimeTs,
    [property: JsonPropertyName("game_stake")] long GameStake,
    [property: JsonPropertyName("game_winlost")] long GameWinlost,
    [property: JsonPropertyName("game_your_bet"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? GameYourBet,
    [property: JsonPropertyName("game_ticket_status")] string GameTicketStatus,
    [property: JsonPropertyName("current_result"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CurrentResult = null,
    [property: JsonPropertyName("game_id"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? GameId = null,
    // Cò Quay Nga's cell alone reads it, and it reads it before its own try: "yyyy-MM-dd HH:mm:ss" of the business zone
    // (SimmsJsonRest.RussianRouletteWhen). Left out of every other game's row, whose cells never ask for it.
    [property: JsonPropertyName("created_time"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CreatedTime = null,
    // Plinko's cell alone: what ONE ball was bet, its "Mức Cược", beside game_stake, the bet on all of them (T648/LSCPlinkoItem.ts:37).
    [property: JsonPropertyName("game_bet_value"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? GameBetValue = null);

/// <summary>The all-games history's page (SimmsJsonRest.AllGamesHistory.cs): the rows and their count, the client's page count (SlotLSCView.ts:101-104).</summary>
internal sealed record AllGamesHistoryReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<AllGamesHistoryRow> Data,
    [property: JsonPropertyName("total")] long Total);

/// <summary>A row: the client copies every key of <c>_source</c> into its cell's data, <c>id</c> as its session (SlotLSCView.ts:110-124).</summary>
internal sealed record AllGamesHistoryRow([property: JsonPropertyName("_source")] AllGamesHistorySource Source);

/// <summary>A round as T625/LSCAllItem.ts:46-204 reads it (Hitclub T626).</summary>
/// <param name="Id">The round as its game shows it: the cell's "Phiên" (:48).</param>
/// <param name="CreatedTimeTs">Epoch milliseconds (:49, convertTimeToString).</param>
/// <param name="GameName">gameNameConvert's key, or the name (:50); never null: replaceGameName reads it unguarded (:229-231).</param>
/// <param name="GameId">The client's id of the game (:82-97); none for a game this wire does not name.</param>
/// <param name="GameStake">What the player staked (:51).</param>
/// <param name="GameWinlost">The net: green above 0, red below, "Hoà" at 0 (:52-62).</param>
/// <param name="AmountAfter">The main balance after the round (:64-69); none where it moved none: the cell says "-".</param>
/// <param name="GameTicketStatus">Win, Lose or Draw; Cancel or REFUND, the cell's "Huỷ" (:70-79).</param>
/// <param name="GameYourBet">The round's detail as the game's case reads it — text, or a JSON of its own (:84-195); none for a game whose
/// id the cell does not read.</param>
/// <param name="CurrentResult">A C5 table's result as its cell reads it, a JSON string (showDetailGameC5, :449-488); none elsewhere.</param>
internal sealed record AllGamesHistorySource(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("created_time_ts")] long CreatedTimeTs,
    [property: JsonPropertyName("game_name")] string GameName,
    [property: JsonPropertyName("game_id"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? GameId,
    [property: JsonPropertyName("game_stake")] long GameStake,
    [property: JsonPropertyName("game_winlost")] long GameWinlost,
    [property: JsonPropertyName("amount_after"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? AmountAfter,
    [property: JsonPropertyName("game_ticket_status")] string GameTicketStatus,
    [property: JsonPropertyName("game_your_bet"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? GameYourBet,
    [property: JsonPropertyName("current_result"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CurrentResult);

/// <summary>[H] T097/LSCTXItem.ts:46-70: three numbers 1-6; the client adds them up for Tài or Xỉu.</summary>
internal sealed record BetHistoryDice(
    [property: JsonPropertyName("dice1")] int Dice1,
    [property: JsonPropertyName("dice2")] int Dice2,
    [property: JsonPropertyName("dice3")] int Dice3);

/// <summary>A slot's <c>game_your_bet</c>: Mini Poker's 5 cards, Kim Cương's 9 symbols (T093/TableCellLSCMiniPoker.ts:40-41, T090/CellLSCKimCuongNew.ts:17-19).</summary>
internal sealed record SlotYourBet([property: JsonPropertyName("symbols")] IReadOnlyList<short> Symbols);

/// <summary>
/// A big slot's <c>game_your_bet</c> (docs/cong/go88/HOP-DONG-SLOT-LON.md §3.12): T073/TableCellLSC_Slot.ts:53-90 and T750/LSCView_ThanTai.ts
/// parse it unguarded, so <c>symbols</c>, <c>betlines</c> and <c>paylines</c> are always there. The cell names a row by the first of the others it
/// finds — "Nổ Hũ", "Kích Hoạt Bonus Game", "Kích Hoạt Free Spin", "Free Spin", each the next one's to overwrite —, any key there at all,
/// even <c>[]</c>: so each is sent only where it is true.
/// </summary>
/// <param name="BetLines">The lines played: the cell's line count, and the line's stake as <c>game_stake</c> over it (TCLS:55, 60).</param>
/// <param name="PayLines">The lines that paid, the pop's among them: the detail draws <c>listLines[lid]</c> of each (LSCT:68-74).</param>
/// <param name="LineWins">What each line of <see cref="PayLines"/> paid, in its order, the pop's line what the pop paid ("Dòng N - Thắng X",
/// LSCT:101-102); none where the lines could not be read again as they were paid.</param>
/// <param name="JackpotLines">A pop's line, on a pop alone ("Nổ Hũ", TCLS:67-72; LSCT:103-105).</param>
/// <param name="BonusWon">What the bonus round paid, on a spin that opened one (TCLS:73-78).</param>
/// <param name="FreeSpinsWon">True on a spin that awarded free spins (TCLS:79-84).</param>
/// <param name="FreeSpin">True on a free spin (TCLS:85-90): its money column is then <c>game_winlost</c> alone (TCLS:109).</param>
internal sealed record BigSlotYourBet(
    [property: JsonPropertyName("symbols")] IReadOnlyList<short> Symbols,
    [property: JsonPropertyName("betlines")] IReadOnlyList<short> BetLines,
    [property: JsonPropertyName("paylines")] IReadOnlyList<short> PayLines,
    [property: JsonPropertyName("wls"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<long>? LineWins,
    [property: JsonPropertyName("jpWL"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<int>? JackpotLines,
    [property: JsonPropertyName("mnrws"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? BonusWon,
    [property: JsonPropertyName("hFS"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? FreeSpinsWon,
    [property: JsonPropertyName("iFS"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? FreeSpin);

/// <summary>
/// T074/SlotLSHView.reloadWithData: <c>data</c>, a page of pops (null ⇒ "Không thể kết nối đến máy chủ, xin thử lại."), and <c>total</c>,
/// every pop there is (the page count). Pha 3, C7b.
/// </summary>
internal sealed record JackpotHistoryReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<JackpotHistoryRow> Data,
    [property: JsonPropertyName("total")] long Total);

/// <param name="Timestamp">Epoch milliseconds: the cells read it with <c>new Date(x)</c> (T074/TableCellLSH.ts:39, 85-95).</param>
internal sealed record JackpotHistoryRow(
    [property: JsonPropertyName("timestamp")] long Timestamp,
    [property: JsonPropertyName("content")] JackpotHistoryContent Content);

/// <param name="DisplayName">The winner's display name; never its login name.</param>
/// <param name="Betting">The stake of the pop.</param>
/// <param name="Jackpot">What the jackpot paid (T074/TableCellLSH.ts:42-50).</param>
/// <param name="GameId">The number the client asked with (199, 202, 206): it only turns on the detail button of four other games.</param>
/// <param name="SessionId">The spin or the session: the portrait cells' label (T074/ItemLshKimCuong.ts:22, ItemLshMiniPoker.ts:26).</param>
/// <param name="Symbols">The slots' symbols as their client draws them (5 cards, 9 diamonds, a big slot's 15); none for Trên Dưới.</param>
/// <param name="JackpotLines">
/// A big slot's pop alone (gameId 204): the lines the detail draws (T074/TableCellLSH.ts:63-68, T750/LSHView_ThanTai.ts:66-81), never
/// missing there — the detail reads its length, and <c>paylines</c> is not sent in its place (docs/cong/go88/HOP-DONG-SLOT-LON.md §3.12).
/// </param>
/// <param name="FreeSpin">A big slot's pop alone: true on a free spin (TCLH:74); none where the spin is no longer kept.</param>
/// <param name="TotalBet">Plinko alone: what the spin staked in all, 0 on the mini game a won "Thử Vận May" opened.</param>
internal sealed record JackpotHistoryContent(
    [property: JsonPropertyName("displayName")] string DisplayName,
    [property: JsonPropertyName("betting")] long Betting,
    [property: JsonPropertyName("jackpot")] long Jackpot,
    [property: JsonPropertyName("gameId")] int GameId,
    [property: JsonPropertyName("sessionId")] long SessionId,
    [property: JsonPropertyName("symbols"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<short>? Symbols,
    [property: JsonPropertyName("jpWL"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<int>? JackpotLines = null,
    [property: JsonPropertyName("iFS"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? FreeSpin = null,
    // Mèo Tài Lộc alone: its cell steps through the tumble and reads neither symbols nor paylines (T074/TableCellLSH.ts:59-70).
    [property: JsonPropertyName("respinSymbols"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IReadOnlyList<short>>? RespinSymbols = null,
    [property: JsonPropertyName("rwls"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IReadOnlyList<MeoTaiLocTierWin>>? Tiers = null,
    // Plinko alone: its cell words a totalBet of 0 as "Thử vận may" and shows the figure otherwise (T648/LSHPlinkoItem.ts:29-33).
    [property: JsonPropertyName("totalBet"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? TotalBet = null);

/// <summary>One symbol that paid on one tier of Mèo Tài Lộc's tumble: <c>{sbId, crd, sbC}</c> (T677/RollerCandy.ts:53-66).</summary>
internal sealed record MeoTaiLocTierWin(
    [property: JsonPropertyName("sbId")] short Symbol,
    [property: JsonPropertyName("crd")] long Amount,
    [property: JsonPropertyName("sbC")] int Count);

/// <summary>Mèo Tài Lộc's free spin multiplier as its history cell reads it: <c>MG.rate</c> (T073/TableCellLSC_Slot.ts:102-107).</summary>
internal sealed record MeoTaiLocRateShown([property: JsonPropertyName("rate")] int Rate);

/// <summary>
/// A spin of Mèo Tài Lộc as its bet-history cell reads it (T073/TableCellLSC_Slot.ts:53-107): the tumble's grids and tiers, and the
/// figures every slot's cell reads before it takes this game's branch. 🔴 No key here may hold the text <c>symbols</c> in lower case:
/// the cell takes the other games' branch on <c>game_your_bet.indexOf("symbols") &gt;= 0</c> (:53).
/// </summary>
internal sealed record MeoTaiLocYourBet(
    [property: JsonPropertyName("respinSymbols")] IReadOnlyList<IReadOnlyList<short>> RespinSymbols,
    [property: JsonPropertyName("rwls")] IReadOnlyList<IReadOnlyList<MeoTaiLocTierWin>> Tiers,
    [property: JsonPropertyName("betlines")] IReadOnlyList<short> BetLines,
    [property: JsonPropertyName("paylines")] IReadOnlyList<short> PayLines,
    [property: JsonPropertyName("wls")] IReadOnlyList<long> LineWins,
    [property: JsonPropertyName("MG"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MeoTaiLocRateShown? Multiplier,
    [property: JsonPropertyName("jpWL"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<int>? JackpotLines,
    [property: JsonPropertyName("hFS"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? FreeSpinsWon,
    [property: JsonPropertyName("iFS"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? FreeSpin);

/// <summary>
/// T611/PopupXepHangGame.requestRanking → showRank (:755-835): <c>data</c>, the ranked players. No <c>event</c>: with one the client draws
/// its "đua top" race instead. Pha 3, C7b.
/// </summary>
internal sealed record TopReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<TopRow> Data);

/// <summary>
/// <see cref="TopReply"/> with the day it ranks, for a game whose popup has the date picker (PXH:358-363: Aviator Classic, docs/cong/go88/
/// HOP-DONG-AVIATOR.md §10.1). showRank shows the picker only when the reply has all three keys (<c>hasOwnProperty</c>, PXH:757-775), so
/// all three are always written, <c>next</c> and <c>prev</c> as <c>null</c> where there is no such day: the client disables that button.
/// The button asks again with the text it was sent (PXH:416, 677-690).
/// </summary>
/// <param name="Date">The business day ranked, <c>dd/MM/yyyy</c>: the one asked when it is in range, today otherwise.</param>
/// <param name="Next">The day after, <c>null</c> when <paramref name="Date"/> is today.</param>
/// <param name="Prev">The day before, <c>null</c> when <paramref name="Date"/> is the range's first.</param>
internal sealed record DatedTopReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<TopRow> Data,
    [property: JsonPropertyName("date"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] string Date,
    [property: JsonPropertyName("next"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Next,
    [property: JsonPropertyName("prev"), JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Prev);

/// <param name="Uid">The player's id as text, as the login's <c>uid</c>: the client marks its own row by it (T611/ItemPoint.ts:28).</param>
/// <param name="Username">The display name: never the login name.</param>
/// <param name="Fullname">The display name too: the row shows it before <c>username</c> (T611/ItemPoint.ts:56-64).</param>
/// <param name="GameWinlost">The player's net winnings of the business day; above 0 (a row below 0 is dropped by the client).</param>
internal sealed record TopRow(
    [property: JsonPropertyName("uid")] string Uid,
    [property: JsonPropertyName("username")] string Username,
    [property: JsonPropertyName("fullname")] string Fullname,
    [property: JsonPropertyName("game_winlost")] long GameWinlost);

/// <summary>The inbox's lists (T621/PopupMail.ts:64-96): <c>data</c>, the mails, the user list's and the system list's alike.</summary>
internal sealed record InboxReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<InboxMail> Data);

/// <summary>A mail as T621/ItemMail.initItem and PopupMail.onItemClick read it.</summary>
/// <param name="Id">The mail's own id: the list's order (newest first) and what a read or a delete names.</param>
/// <param name="Type">"SYSTEM" counts as a system mail, anything else as the player's own (ItemMail.ts:35-39).</param>
/// <param name="Title">The list's line, upper-cased by the client (ItemMail.ts:44): never null.</param>
/// <param name="Description">The open mail's heading, through processLink (PopupMail.ts:117, :230-245): never null.</param>
/// <param name="Content">The open mail's text: <c>[link=…]…[/link]</c>, <c>[link]…[/link]</c> and <c>&lt;gc&gt;…&lt;/gc&gt;</c> are drawn (:118-123, :225-250).</param>
/// <param name="Status">"READ" or "UNREAD", read unguarded (PopupMail.ts:74).</param>
/// <param name="CreatedTime">When it was sent, "dd/MM/yyyy HH:mm:ss" in the business time zone: the list shows its first ten characters (ItemMail.ts:41-42).</param>
internal sealed record InboxMail(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("content")] string Content,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("created_time")] string CreatedTime);

/// <summary>The bell's count (Go88 T606/GamePlayManager.ts:892-903, Hitclub :813-822): <c>data[0]</c>.</summary>
internal sealed record InboxCountReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<InboxCount> Data);

/// <param name="InboxUser">The player's unread mails: countInbox_CaNhan.</param>
/// <param name="InboxSystem">The system list's, always 0: countInbox_HeThong.</param>
internal sealed record InboxCount(
    [property: JsonPropertyName("inbox_user")] int InboxUser,
    [property: JsonPropertyName("inbox_system")] int InboxSystem);

/// <summary>A read's or a delete's body (PopupMail.ts:126-130, :146-149): the mail's id, as the list sent it.</summary>
internal sealed record MailIdForm([property: JsonPropertyName("id")] long? Id);

/// <summary>The quests' list and count (T586/EventController.ts:151-180, T606/GamePlayManager.getCountEvents): <c>data[0]</c>.</summary>
internal sealed record QuestReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<QuestBoard> Data);

/// <summary>The day's quests and the standing ones: the popup lists the day's, then the others (EventController.ts:243-271).</summary>
internal sealed record QuestBoard(
    [property: JsonPropertyName("daily")] QuestGroup Daily,
    [property: JsonPropertyName("normal")] QuestGroup Normal);

/// <param name="TotalStart">The quests not done yet: the lobby's badge adds the two groups' (EventController.ts:173).</param>
/// <param name="TotalFinished">The quests done and not yet claimed (GamePlayManager.ts:924).</param>
/// <param name="Data">The quests; their <c>.length</c> is read unguarded, so always an array.</param>
internal sealed record QuestGroup(
    [property: JsonPropertyName("total_start")] int TotalStart,
    [property: JsonPropertyName("total_finished")] int TotalFinished,
    [property: JsonPropertyName("data")] IReadOnlyList<QuestItem> Data);

/// <summary>One quest of a group (T587/ItemData.ts:53-127, initItem).</summary>
/// <param name="Code">Sent back to claim it, with <paramref name="Type"/> (sendAPIGet, :153-159).</param>
/// <param name="Type">"daily" or "normal": its group.</param>
/// <param name="Title">lblTitle (:58); the claim's toast quotes it (:167).</param>
/// <param name="Content">lblContent (:59).</param>
/// <param name="Amount">The reward: formatMoneyNumberWithColom(t.amount) (:61).</param>
/// <param name="Status">"START", "FINISHED" or "RECEIVED": always there, localeCompare'd unguarded (:80, :86; EventController.ts:157-171).</param>
/// <param name="Number">The progress, at most the target: "(number/rolling)" or "(number/value)" (:66-78).</param>
/// <param name="Rolling">A daily quest's target (:77); absent from a standing one's.</param>
/// <param name="Value">A standing quest's target, ≥ 1e6 written short (:66); absent from a daily one's.</param>
/// <param name="GameId">The tile a "Đi tới" button opens (onScrollBanner, onClickIConGame — :96-106); absent where there is no button.</param>
internal sealed record QuestItem(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("content")] string Content,
    [property: JsonPropertyName("amount")] long Amount,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("number")] long Number,
    [property: JsonPropertyName("rolling"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? Rolling,
    [property: JsonPropertyName("value"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? Value,
    [property: JsonPropertyName("game_id"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? GameId);

/// <summary>A reward's body (T587/ItemData.ts:153-159): the quest's code and group, as the list sent them.</summary>
internal sealed record QuestRewardForm(
    [property: JsonPropertyName("code")] string? Code,
    [property: JsonPropertyName("type")] string? Type);

/// <summary>The VIP profile (T627/LoyaltyService.ts:66-81): <c>data</c> is the object itself, not an array.</summary>
internal sealed record LoyaltyProfileReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] LoyaltyProfile Data);

/// <summary>What LayerLoyalty.bindProfile reads without a guard, and the badge's rewards; every other key it tests for undefined.</summary>
/// <param name="CurrentLevel">"VIP3", "SVIP"; empty: no level, no badge (LoyaltyService.isNonVipLevel).</param>
/// <param name="NextLevel">Empty: no next level, its group hidden (LayerLoyalty.bindDepositProgress, which prints it unguarded).</param>
internal sealed record LoyaltyProfile(
    [property: JsonPropertyName("current_level")] string CurrentLevel,
    [property: JsonPropertyName("next_level")] string NextLevel,
    [property: JsonPropertyName("reward")] LoyaltyRewards Reward);

/// <summary>The rewards waiting: any above 0 shows the gift on the popup's tab (PopupUserInfo.ts:174-178).</summary>
internal sealed record LoyaltyRewards(
    [property: JsonPropertyName("total_reward_level_up")] long LevelUp,
    [property: JsonPropertyName("total_reward_turn")] long Turn);

/// <summary>The rooms of the lobby's "Livestream" tile (T585/LiveStreamRoom.ts:96-105): taken only with <c>status</c> "OK" and an array.</summary>
internal sealed record LiveCasinoReply(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("code")] int Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("data")] IReadOnlyList<LiveCasinoRoom> Data);

/// <summary>
/// A room as RoomItem.ts draws and opens it. Its other keys are read only for another studio's room (<c>need_token</c>, <c>launch_url</c>) or
/// shown nowhere (<c>meta_data.tid</c>: the scene hides the label it writes), so they are not sent.
/// </summary>
/// <param name="GameId">The lobby tile whose scene a tap opens; without one the room is not drawn (LiveStreamRoom.ts buildItemCache).</param>
/// <param name="Icon">A frame of the scene's atlases, or a path beginning with "/": an image it loads.</param>
/// <param name="Name">Drawn only when the icon cannot be.</param>
/// <param name="Index">The rooms are sorted by it (ascending).</param>
/// <param name="State">1 open, 2 under maintenance.</param>
internal sealed record LiveCasinoRoom(
    [property: JsonPropertyName("game_id")] string GameId,
    [property: JsonPropertyName("provider")] string Provider,
    [property: JsonPropertyName("group")] string Group,
    [property: JsonPropertyName("game_name")] string Name,
    [property: JsonPropertyName("icon")] string Icon,
    [property: JsonPropertyName("is_hot")] bool Hot,
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("status")] int State);
