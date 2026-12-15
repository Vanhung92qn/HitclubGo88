using System.Text;

namespace Platform.Architecture.Tests;

/// <summary>
/// The three seams of the card-table frame are FROZEN (docs/THIET-KE-P6.md §9 P6.0c, V2): the store's contract, what a
/// game implements, and where the socket gateway meets the tables. Four streams build against them in parallel, so a
/// signature that moves under one of them breaks the others silently. So is the seam of the hosts' blocks (step B1 of
/// docs/KE-HOACH-TAI-CAU-TRUC.md §2.3): the hosts and every line's games are built against it. Each seam file must say, token for token, what its
/// frozen listing under FrozenSeams/ says — comments and layout apart: a doc comment may be made clearer, a signature may
/// not change. A change here is the lead's decision: the listing is updated in the SAME commit as the seam, on purpose.
/// </summary>
public sealed class FrozenSeamsTests
{
    private const string ListingFolder = "backend/tests/Platform.Architecture.Tests/FrozenSeams";

    public static TheoryData<string, string, string, int> Seams => new()
    {
        // Seam, frozen listing, a signature the listing must contain, and the least characters of code it holds: a check that looked at
        // nothing proves nothing.
        {
            "backend/src/Platform.Infrastructure/Tables/TableStoreContract.cs",
            "TableStoreContract.frozen.txt",
            "Task<MoneyOutcome<HeldRound, HoldRefusal>> HoldAsync(HoldRequest request, CancellationToken cancellationToken);",
            1_000
        },
        {
            "backend/src/Platform.GameHost/Tables/Abstractions/TableGame.cs",
            "TableGame.frozen.txt",
            "RoundStep Handle(int seat, long command, JsonObject body);",
            1_000
        },
        {
            "backend/src/Platform.GameHost/Tables/Abstractions/RoomGateway.cs",
            "RoomGateway.frozen.txt",
            "bool Tell(RoomBinding to, WireFrame frame);",
            1_000
        },
        {
            "backend/src/Platform.Infrastructure/Hosting/Modules/HostModuleContracts.cs",
            "HostModuleContracts.frozen.txt",
            "void MapEndpoints(WebApplication app);",
            400
        },
    };

    [Theory]
    [MemberData(nameof(Seams))]
    public void A_seam_says_token_for_token_what_its_frozen_listing_says(string seamPath, string listingName, string knownSignature, int leastCharacters)
    {
        var seam = Tokens(Read(seamPath));
        var frozen = Tokens(Read($"{ListingFolder}/{listingName}"));

        Assert.Contains(Tokens(knownSignature), frozen, StringComparison.Ordinal);
        Assert.True(frozen.Length > leastCharacters, $"{listingName} holds {frozen.Length} characters of code: the listing itself is broken.");
        if (seam != frozen)
        {
            var at = Enumerable.Range(0, Math.Min(seam.Length, frozen.Length)).FirstOrDefault(i => seam[i] != frozen[i], Math.Min(seam.Length, frozen.Length));
            Assert.Fail(
                $"{seamPath} no longer says what {listingName} froze. A seam changes only through the lead, with its listing, in one commit.\n"
                + $"frozen: …{Around(frozen, at)}…\n"
                + $"seam:   …{Around(seam, at)}…");
        }
    }

    /// <summary>
    /// A seam is signatures and the comments that are their contract: a body in one means the seam is in the wrong place.
    /// (A property initialised from a primary constructor's parameter is the one thing that looks like code.)
    /// </summary>
    [Theory]
    [MemberData(nameof(Seams))]
    public void A_seam_holds_no_logic(string seamPath, string listingName, string knownSignature, int leastCharacters)
    {
        var code = WithoutComments(Read(seamPath));

        Assert.Contains(Tokens(knownSignature), Tokens(code), StringComparison.Ordinal);
        Assert.True(Tokens(code).Length > leastCharacters, $"{seamPath} holds {Tokens(code).Length} characters of code: the check read the wrong file.");
        Assert.NotEmpty(listingName);
        var found = Logic.Where(word => code.Contains(word, StringComparison.Ordinal)).ToList();
        Assert.True(found.Count == 0, $"{seamPath} holds logic ({string.Join(", ", found)}): a seam has no bodies.");
    }

    private static readonly string[] Logic =
        ["=>", "return ", "throw ", "await ", " if ", " if(", "while ", "for (", "foreach ", "switch ", " new ", "new(", "static ", "this."];

    private static string Read(string pathRelativeToRepository)
    {
        var path = Path.Combine(RepositoryLayout.RepositoryRoot, pathRelativeToRepository);
        Assert.True(File.Exists(path), $"{pathRelativeToRepository} is missing.");
        return File.ReadAllText(path);
    }

    /// <summary>The code of a file without its comments and without any white space.</summary>
    private static string Tokens(string source) => string.Concat(WithoutComments(source).Where(c => !char.IsWhiteSpace(c)));

    /// <summary>
    /// Line comments (documentation comments among them) and block comments removed; a string or character literal is
    /// copied whole, so that a "//" inside one stays code.
    /// </summary>
    private static string WithoutComments(string source)
    {
        var code = new StringBuilder(source.Length);
        for (var i = 0; i < source.Length; i++)
        {
            var c = source[i];
            var next = i + 1 < source.Length ? source[i + 1] : '\0';
            if (c == '/' && next == '/')
            {
                while (i < source.Length && source[i] != '\n')
                {
                    i++;
                }

                code.Append('\n');
            }
            else if (c == '/' && next == '*')
            {
                var end = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? source.Length : end + 1;
                code.Append(' ');
            }
            else if (c is '"' or '\'')
            {
                var start = i++;
                while (i < source.Length && source[i] != c)
                {
                    i += source[i] == '\\' ? 2 : 1;
                }

                code.Append(source, start, Math.Min(i, source.Length - 1) - start + 1);
            }
            else
            {
                code.Append(c);
            }
        }

        return code.ToString();
    }

    private static string Around(string text, int at) => text[Math.Max(0, at - 70)..Math.Min(text.Length, at + 70)];
}
