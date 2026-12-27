using Games.RongHo.Ktek;

namespace Games.RongHo.Tests.Ktek;

/// <summary>Every deal of the Ktek bundle's one-deck shoe, written from the rules and not from the code under test: the
/// 52 × 51 ordered pairs of two DIFFERENT cards, each dealt as often as any other.</summary>
internal static class KtekDeals
{
    public const int Count = 52 * 51;

    public static IEnumerable<Coup> All()
    {
        for (var dragon = 0; dragon < Card.Kinds; dragon++)
        {
            for (var tiger = 0; tiger < Card.Kinds; tiger++)
            {
                if (dragon != tiger)
                {
                    yield return new Coup(Card.OfKind(dragon), Card.OfKind(tiger));
                }
            }
        }
    }
}
