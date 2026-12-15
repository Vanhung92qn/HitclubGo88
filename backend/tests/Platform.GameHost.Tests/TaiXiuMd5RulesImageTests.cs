using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Games.TaiXiu;
using Games.TaiXiu.Md5;
using Microsoft.Extensions.Configuration;
using Platform.GameHost.Games.TaiXiu.Md5;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu MD5's remote FAQ images (docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §11 item 3; step M6): their text and numbers live in
/// tools/faq-images/txmd5.json, tools/faq-images/render.mjs draws them and writes their lock beside them
/// (backend/src/Platform.Api/Dialects/SimmsJson/Faq). Here: every number in them is what the code does — a host without settings —, the
/// example is a true commitment, every line names a source that exists, and the images are the ones drawn from the sources as they are now:
/// a number changed in the code, or a line changed without drawing again, fails.
/// </summary>
public sealed partial class TaiXiuMd5RulesImageTests
{
    private static readonly string Root = RepositoryRoot();

    private static readonly string Tools = Path.Combine(Root, "tools", "faq-images");

    private static readonly string Faq = Path.Combine(Root, "backend", "src", "Platform.Api", "Dialects", "SimmsJson", "Faq");

    private static readonly JsonElement Manifest = Read(Path.Combine(Tools, "txmd5.json"));

    private static readonly JsonElement Lock = Read(Path.Combine(Faq, "txmd5.lock.json"));

    [Fact]
    public void Every_number_in_the_images_is_what_the_code_does()
    {
        var everyDice = (
            from first in Enumerable.Range(1, 6)
            from second in Enumerable.Range(1, 6)
            from third in Enumerable.Range(1, 6)
            select new Dice(first, second, third)).ToList();
        var tai = everyDice.Where(d => d.Winner == Side.Tai).Select(d => d.Total).ToList();
        var xiu = everyDice.Where(d => d.Winner == Side.Xiu).Select(d => d.Total).ToList();
        var host = TaiXiuMd5Options.FromConfiguration(new ConfigurationBuilder().Build());
        var stake = Number("exampleStake");

        var pinned = new Dictionary<string, long>
        {
            ["taiFrom"] = tai.Min(),
            ["taiTo"] = tai.Max(),
            ["xiuFrom"] = xiu.Min(),
            ["xiuTo"] = xiu.Max(),
            ["returnBasisPoints"] = Md5Settlement.WinReturnBasisPoints,
            ["exampleStake"] = stake,
            ["exampleReturn"] = Md5Settlement.ReturnOf(stake),
            ["minimumStake"] = host.Rounds.Round.MinimumStake,
            ["betCap"] = host.Limits.BetCap,
            ["roundCap"] = host.Limits.RoundCap,
            ["keyLength"] = Md5Commitment.KeyLength,
            ["md5Length"] = Md5Commitment.Md5Of(string.Empty).Length,
        };

        // Every number of the manifest, and only those: one added to the images without a pin here fails.
        Assert.Equal(
            pinned.OrderBy(p => p.Key, StringComparer.Ordinal),
            Manifest.GetProperty("numbers").EnumerateObject().Select(n => KeyValuePair.Create(n.Name, n.Value.GetProperty("value").GetInt64()))
                .OrderBy(p => p.Key, StringComparer.Ordinal));
    }

    [Fact]
    public void The_example_is_a_commitment_to_its_own_dice_and_key()
    {
        var example = Manifest.GetProperty("example");
        var faces = example.GetProperty("dice").EnumerateArray().Select(d => d.GetInt32()).ToArray();
        var key = example.GetProperty("key").GetString();
        var resultString = Md5Commitment.ResultString(example.GetProperty("sid").GetInt64(), new Dice(faces[0], faces[1], faces[2]), key!);

        Assert.True(Md5Commitment.IsKey(key));
        Assert.Equal(resultString, example.GetProperty("rs").GetString());
        Assert.Equal(Md5Commitment.Md5Of(resultString), example.GetProperty("md5").GetString());
    }

    [Fact]
    public void Every_line_names_a_source_and_fills_only_known_marks()
    {
        var marks = Manifest.GetProperty("numbers").EnumerateObject().Select(n => n.Name)
            .Concat(["sid", "rs", "md5", "key"]).ToHashSet(StringComparer.Ordinal);
        var lines = Manifest.GetProperty("sections").EnumerateObject()
            .SelectMany(s => s.Value.GetProperty("lines").EnumerateArray()).ToList();
        var sources = lines.Select(l => l.GetProperty("source").GetString())
            .Concat(Manifest.GetProperty("numbers").EnumerateObject().Select(n => n.Value.GetProperty("source").GetString()))
            .Append(Manifest.GetProperty("example").GetProperty("source").GetString())
            .Append(Manifest.GetProperty("guide").GetProperty("source").GetString())
            .ToList();
        var checkedInRepository = 0;

        Assert.All(lines, line => Assert.All(
            Mark().Matches(line.GetProperty("text").GetString()!).Select(m => m.Groups["name"].Value),
            name => Assert.Contains(name, marks)));
        foreach (var source in sources)
        {
            Assert.False(string.IsNullOrWhiteSpace(source));
            foreach (var part in source!.Split("; "))
            {
                Assert.True(part.StartsWith("repo:", StringComparison.Ordinal) || part.StartsWith("client:", StringComparison.Ordinal), part);
                var repository = RepositorySource().Match(part);
                if (!part.StartsWith("repo:", StringComparison.Ordinal))
                {
                    continue;
                }

                Assert.True(repository.Success, part);
                var file = Path.Combine(Root, repository.Groups["path"].Value);
                Assert.True(File.Exists(file), part);
                var last = repository.Groups["lines"].Value.Split(',', '-').Select(int.Parse).Max();
                Assert.True(File.ReadAllLines(file).Length >= last, part);
                checkedInRepository++;
            }
        }

        // Seen: the lines and the sources were there to check (a manifest read wrongly would pass on nothing).
        Assert.True(lines.Count >= 15 && checkedInRepository >= 25, $"{lines.Count} lines, {checkedInRepository} sources of this repository");
    }

    [Fact]
    public void The_images_are_the_ones_drawn_from_the_sources_as_they_are()
    {
        var lockedSources = Lock.GetProperty("sources").EnumerateObject().ToDictionary(s => s.Name, s => s.Value.GetString(), StringComparer.Ordinal);
        var sourceFiles = Directory.EnumerateFiles(Tools, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(Root, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList();
        var lockedImages = Lock.GetProperty("images").EnumerateObject().ToList();
        var drawn = Manifest.GetProperty("images").EnumerateArray().ToList();

        // Every file of tools/faq-images is locked, as it is now.
        Assert.Equal(sourceFiles, lockedSources.Keys.Order(StringComparer.Ordinal));
        Assert.All(sourceFiles, f => Assert.Equal(lockedSources[f], Sha256(Path.Combine(Root, f))));

        // Every image the manifest draws is in the api's folder, as drawn, and nothing else is.
        Assert.Equal(
            drawn.Select(i => $"{i.GetProperty("name").GetString()}.png").Order(StringComparer.Ordinal),
            Directory.EnumerateFiles(Faq, "*.png").Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(drawn.Select(i => i.GetProperty("name").GetString()).Order(StringComparer.Ordinal), lockedImages.Select(i => i.Name).Order(StringComparer.Ordinal));
        foreach (var image in drawn)
        {
            var name = image.GetProperty("name").GetString()!;
            var locked = Lock.GetProperty("images").GetProperty(name);
            var file = Path.Combine(Faq, $"{name}.png");
            Assert.Equal(locked.GetProperty("sha256").GetString(), Sha256(file));
            Assert.Equal(image.GetProperty("key").GetString(), locked.GetProperty("key").GetString());
            Assert.Equal(
                (image.GetProperty("width").GetInt32(), image.GetProperty("height").GetInt32()),
                PngSize(file));
        }
    }

    private static long Number(string name) => Manifest.GetProperty("numbers").GetProperty(name).GetProperty("value").GetInt64();

    private static JsonElement Read(string file)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(file));
        return document.RootElement.Clone();
    }

    private static string Sha256(string file) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)));

    // A PNG's width and height: the IHDR chunk, big-endian, at bytes 16-23 after the signature.
    private static (int Width, int Height) PngSize(string file)
    {
        var head = File.ReadAllBytes(file).AsSpan(0, 24);
        Assert.True(head[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }), file);
        return (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(head[16..20]), System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(head[20..24]));
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "backend", "src")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository's root was not found.");
    }

    [GeneratedRegex(@"\$\{(?<name>[A-Za-z][A-Za-z0-9]*)(?:\|ratio)?\}")]
    private static partial Regex Mark();

    [GeneratedRegex(@"^repo:(?<path>[^:]+):(?<lines>\d+(?:[-,]\d+)*)$")]
    private static partial Regex RepositorySource();
}
