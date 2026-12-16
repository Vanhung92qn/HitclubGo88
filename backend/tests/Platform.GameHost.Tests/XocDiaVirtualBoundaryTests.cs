using System.Reflection;
using Npgsql;
using Platform.Core.Ledger;
using Platform.GameHost.Games.XocDia;
using Platform.GameHost.Games.XocDia.Classic;
using Platform.GameHost.Games.XocDia.SevenGates;
using Platform.GameHost.Games.XocDia.TuLinh;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.XocDia;
using Platform.Infrastructure.Ledger;

namespace Platform.GameHost.Tests;

/// <summary>
/// The money boundary of the virtual tables (lead, 2026-10-17): what their guests and their crowd bet is told, never written — so
/// no type of the virtual tables, their plans, their guests or their chatter can even hold a way to money or the database: no
/// field, constructor or method of theirs, nor of a type nested in them, names the bet writer, a round store, the ledger, a
/// balance read or a data source. Checked on the family's types and each version's.
/// </summary>
public sealed class XocDiaVirtualBoundaryTests
{
    private static readonly Type[] Forbidden =
    [
        typeof(XocDiaBetWriter), typeof(IXocDiaRoundStore), typeof(XocDiaRoundStore), typeof(IXocDiaChat), typeof(PostgresLedger),
        typeof(ILedger), typeof(ILedgerAccounts), typeof(BalanceReader), typeof(DatabaseWork), typeof(NpgsqlDataSource),
        // The jackpot's store too (LAB ONLY): what the table staked is handed over, never written by the table.
        typeof(JackpotStore),
    ];

    private static readonly Type[] VirtualTypes =
    [
        typeof(XocDiaVirtualTable), typeof(XocDiaVirtualPlan), typeof(XocDiaGuests), typeof(XocDiaVirtualRhythm), typeof(XocDiaVirtualChips),
        typeof(XocDiaRoomShape), typeof(XocDiaBotChatter), typeof(IXocDiaChatVoice), typeof(XocDiaPerson), typeof(XocDiaGuest),
        typeof(XocDiaShownBets), typeof(XocDiaGuestMoney), typeof(XocDiaRoomGuests), typeof(XocDiaVirtualRound), typeof(XocDiaVirtualFrame),
        typeof(XocDiaTuLinhVirtualTable), typeof(XocDiaTuLinhVirtualPlan), typeof(XocDiaTuLinhGuests), typeof(XocDiaTuLinhVirtualShape),
        typeof(XocDiaTuLinhBotChatter), typeof(XocDiaTuLinhChatComposer), typeof(XocDiaTuLinhChatVoice),
        typeof(XocDiaSevenGatesVirtualTable), typeof(XocDiaSevenGatesVirtualShape), typeof(XocDiaSevenGatesBotChatter), typeof(XocDiaSevenGatesChatComposer),
        typeof(XocDiaSevenGatesChatVoice), typeof(XocDiaClassicSeating),
        typeof(XocDiaPlannedBets), typeof(XocDiaJackpotNames), typeof(XocDiaTuLinhJackpot),
    ];

    private const BindingFlags Everything = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    [Fact]
    public void No_virtual_table_type_holds_a_way_to_money_or_the_database()
    {
        var reached = new List<string>();
        foreach (var type in VirtualTypes.SelectMany(WithNested))
        {
            foreach (var (where, used) in Signatures(type))
            {
                if (Forbidden.Any(forbidden => Mentions(used, forbidden)))
                {
                    reached.Add($"{type.Name}.{where}: {used.Name}");
                }
            }
        }

        Assert.Empty(reached);
    }

    private static IEnumerable<Type> WithNested(Type type) => [type, .. type.GetNestedTypes(Everything).SelectMany(WithNested)];

    // Every type a field, a property, a constructor's or method's parameters and a method's return name.
    private static IEnumerable<(string Where, Type Used)> Signatures(Type type)
    {
        foreach (var field in type.GetFields(Everything))
        {
            yield return (field.Name, field.FieldType);
        }

        foreach (var property in type.GetProperties(Everything))
        {
            yield return (property.Name, property.PropertyType);
        }

        foreach (var constructor in type.GetConstructors(Everything))
        {
            foreach (var parameter in constructor.GetParameters())
            {
                yield return (".ctor(" + parameter.Name + ")", parameter.ParameterType);
            }
        }

        foreach (var method in type.GetMethods(Everything))
        {
            yield return (method.Name, method.ReturnType);
            foreach (var parameter in method.GetParameters())
            {
                yield return (method.Name + "(" + parameter.Name + ")", parameter.ParameterType);
            }
        }
    }

    // Whether `used` is `forbidden`, derives from it, or names it as a generic argument, an element or a delegate's signature.
    private static bool Mentions(Type used, Type forbidden)
    {
        if (forbidden.IsAssignableFrom(used) || used == forbidden)
        {
            return true;
        }

        if (used.HasElementType && used.GetElementType() is { } element && Mentions(element, forbidden))
        {
            return true;
        }

        if (used.IsGenericType && used.GetGenericArguments().Any(argument => Mentions(argument, forbidden)))
        {
            return true;
        }

        return typeof(Delegate).IsAssignableFrom(used) && used.GetMethod("Invoke") is { } invoke
            && (Mentions(invoke.ReturnType, forbidden) || invoke.GetParameters().Any(parameter => Mentions(parameter.ParameterType, forbidden)));
    }
}
