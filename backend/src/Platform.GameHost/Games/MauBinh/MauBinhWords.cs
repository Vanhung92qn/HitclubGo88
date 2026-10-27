namespace Platform.GameHost.Games.MauBinh;

/// <summary>
/// The words a Mậu Binh player reads when a command is refused (<c>[5,{cmd:1,mgs}]</c>, to the sender alone). The
/// client never sends what would be refused (its buttons follow its own state), so a player reads this only after a
/// command a client of the original build would not send. Approved by the owner on 2026-10-28 (docs/THIET-KE-MAU-BINH.md §5).
/// A refused declaration has no words: the client says its own "Báo Binh không thành công!" (<c>{cmd:1,c:600}</c>).
/// </summary>
internal static class MauBinhWords
{
    public const string BadCommand = "Thao tác không hợp lệ.";
}
