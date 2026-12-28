using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Platform.GameHost.Tests;

/// <summary>
/// Every manifest of tools/faq-images (txmd5.json: Tài Xỉu MD5, docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §11 item 3; taixiu.json: Tài Xỉu
/// 100, docs/cong/go88/HOP-DONG-TAI-XIU.md §6; lodest.json: Lô Đề Siêu Tốc MD5, docs/cong/go88/HOP-DONG-LO-DE.md §7.2;
/// xocdia.json: Xóc Đĩa 2009, docs/cong/go88/HOP-DONG-XOC-DIA.md §20; aviator.json: Aviator, docs/cong/go88/HOP-DONG-AVIATOR.md §1;
/// live.json: Live Tài Xỉu 2305 and the eight C5 tables, docs/cong/THIET-KE-C5-DOI-B.md §2.15;
/// batmon.json: Bát Môn 601, docs/cong/go88/HOP-DONG-BAT-MON.md §2; longtu.json: Long Tu 612, docs/cong/go88/HOP-DONG-LONG-TU.md §10;
/// daovang.json: Đào Vàng 607, docs/cong/go88/HOP-DONG-DAO-VANG.md §16; plinko.json: Plinko 608, docs/cong/go88/HOP-DONG-PLINKO.md §16;
/// russianroulette.json: Cò Quay Nga 611, docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §10; tamhoa.json: Tam Hoa 602,
/// docs/cong/go88/HOP-DONG-TAM-HOA.md §10):
/// render.mjs draws each one's images and writes its lock beside them
/// (backend/src/Platform.Api/Dialects/SimmsJson/Faq/&lt;manifest&gt;.lock.json). Here, for each: every line names a source that exists
/// and fills only what render.mjs fills, and the images are the ones drawn from the sources as they are now — a line, the template, the
/// drawer or a font changed without drawing again fails. What each manifest says is pinned by its own class: Tài Xỉu MD5's, Lô Đề Siêu
/// Tốc MD5's, Xóc Đĩa 2009's, Aviator's and Bát Môn's numbers to the code (<see cref="TaiXiuMd5RulesImageTests"/>,
/// <see cref="LoDeMd5RulesImageTests"/>, <see cref="XocDiaRulesImageTests"/>, <see cref="AviatorRulesImageTests"/>,
/// <see cref="BatMonRulesImageTests"/>, <see cref="HacHongRulesImageTests"/>, <see cref="LongTuRulesImageTests"/>, <see cref="DaoVangRulesImageTests"/>,
/// <see cref="PlinkoRulesImageTests"/>, <see cref="RussianRouletteRulesImageTests"/>, <see cref="TamHoaRulesImageTests"/>), Tài Xỉu 100's text to the operator's own popup
/// (<see cref="TaiXiuRulesImageTests"/>).
/// </summary>
public sealed partial class FaqImagesTests
{
    /// <summary>Every manifest, by its file's name without <c>.json</c>: one more in the folder and not here fails.</summary>
    private static readonly string[] Names = ["aviator", "batmon", "baucuabonus", "daovang", "hachong", "live", "lodest", "longtu", "plinko", "russianroulette", "taixiu", "tamhoa", "txmd5", "xocdia"];

    /// <summary>What each manifest holds at least, seen by the test: its lines, and its sources in this repository.</summary>
    private static readonly Dictionary<string, (int Lines, int Sources)> Least = new(StringComparer.Ordinal) { ["aviator"] = (15, 25), ["batmon"] = (14, 36), ["baucuabonus"] = (15, 20), ["daovang"] = (16, 30), ["hachong"] = (15, 38), ["live"] = (60, 150), ["lodest"] = (15, 25), ["longtu"] = (15, 40), ["plinko"] = (15, 15), ["russianroulette"] = (14, 25), ["taixiu"] = (7, 7), ["tamhoa"] = (8, 20), ["txmd5"] = (15, 25), ["xocdia"] = (24, 40) };

    public static TheoryData<string> Manifests() => new(Names);

    [Fact]
    public void The_manifests_are_the_ones_tested_and_the_api_folder_holds_their_images_and_locks_alone()
    {
        var manifests = Directory.EnumerateFiles(FaqImageFiles.Tools, "*.json").Select(Path.GetFileNameWithoutExtension).Order(StringComparer.Ordinal).ToList();
        var drawn = manifests.SelectMany(m => FaqImageFiles.Manifest(m!).GetProperty("images").EnumerateArray().Select(i => i.GetProperty("name").GetString())).ToList();

        Assert.Equal(Names, manifests);
        // No image is drawn by two manifests (render.mjs stops on it too): each name is one file.
        Assert.Equal(drawn.Count, drawn.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(
            drawn.Select(i => $"{i}.png").Order(StringComparer.Ordinal),
            Directory.EnumerateFiles(FaqImageFiles.Faq, "*.png").Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(
            manifests.Select(m => $"{m}.lock.json").Order(StringComparer.Ordinal),
            Directory.EnumerateFiles(FaqImageFiles.Faq, "*.json").Select(Path.GetFileName).Order(StringComparer.Ordinal));

        // Seen: every game's images were there (a folder read wrongly would pass on nothing).
        Assert.Contains("aviator-rules-landscape", drawn);
        Assert.Contains("baucuabonus-rules-landscape", drawn);
        Assert.Contains("daovang-rules-landscape", drawn);
        Assert.Contains("hachong-hu-landscape", drawn);
        Assert.Contains("live-roulette-landscape", drawn);
        Assert.Contains("longtu-rules-landscape", drawn);
        Assert.Contains("russianroulette-rules-landscape", drawn);
        Assert.Contains("taixiu-rules-landscape", drawn);
        Assert.Contains("tamhoa-rules-landscape", drawn);
        Assert.Contains("txmd5-rules-landscape", drawn);
        Assert.Contains("xocdia-hu-landscape", drawn);
    }

    [Theory]
    [MemberData(nameof(Manifests))]
    public void Every_line_names_a_source_and_fills_only_known_marks(string name)
    {
        var manifest = FaqImageFiles.Manifest(name);
        var numbers = manifest.GetProperty("numbers").EnumerateObject().Select(n => n.Name).ToHashSet(StringComparer.Ordinal);
        // render.mjs fills a number, formatted or not, or else a field of the example, unformatted.
        var examples = manifest.TryGetProperty("example", out var example)
            ? example.EnumerateObject().Select(f => f.Name).ToHashSet(StringComparer.Ordinal)
            : [];
        var lines = manifest.GetProperty("sections").EnumerateObject().SelectMany(s => s.Value.GetProperty("lines").EnumerateArray()).ToList();
        var sources = Sources(manifest).ToList();
        var checkedInRepository = 0;

        Assert.All(lines, line =>
        {
            var text = line.GetProperty("text").GetString()!;
            Assert.True(line.TryGetProperty("source", out _), text);
            foreach (Match mark in Mark().Matches(text))
            {
                var known = numbers.Contains(mark.Groups["name"].Value)
                    || (!mark.Groups["format"].Success && examples.Contains(mark.Groups["name"].Value));
                Assert.True(known, mark.Value);
            }

            Assert.DoesNotContain("${", Mark().Replace(text, string.Empty), StringComparison.Ordinal);
        });
        foreach (var source in sources)
        {
            Assert.False(string.IsNullOrWhiteSpace(source));
            foreach (var part in source!.Split("; "))
            {
                Assert.True(part.StartsWith("repo:", StringComparison.Ordinal) || part.StartsWith("client:", StringComparison.Ordinal), part);
                if (!part.StartsWith("repo:", StringComparison.Ordinal))
                {
                    continue;
                }

                var repository = RepositorySource().Match(part);
                Assert.True(repository.Success, part);
                var file = Path.Combine(FaqImageFiles.Root, repository.Groups["path"].Value);
                Assert.True(File.Exists(file), part);
                var last = repository.Groups["lines"].Value.Split(',', '-').Select(int.Parse).Max();
                Assert.True(File.ReadAllLines(file).Length >= last, part);
                checkedInRepository++;
            }
        }

        // Seen: the lines and the sources were there to check (a manifest read wrongly would pass on nothing).
        Assert.True(lines.Count >= Least[name].Lines && checkedInRepository >= Least[name].Sources, $"{name}: {lines.Count} lines, {checkedInRepository} sources of this repository");
    }

    [Theory]
    [MemberData(nameof(Manifests))]
    public void The_images_are_the_ones_drawn_from_the_sources_as_they_are(string name)
    {
        var manifest = FaqImageFiles.Manifest(name);
        var locked = FaqImageFiles.Read(Path.Combine(FaqImageFiles.Faq, $"{name}.lock.json"));
        var lockedSources = locked.GetProperty("sources").EnumerateObject().ToDictionary(s => s.Name, s => s.Value.GetString(), StringComparer.Ordinal);
        // Every file of tools/faq-images is this manifest's source but the other manifests.
        var sourceFiles = Directory.EnumerateFiles(FaqImageFiles.Tools, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(FaqImageFiles.Root, f).Replace('\\', '/'))
            .Where(f => !f.EndsWith(".json", StringComparison.Ordinal) || f == $"tools/faq-images/{name}.json")
            .Order(StringComparer.Ordinal).ToList();
        var drawn = manifest.GetProperty("images").EnumerateArray().ToList();
        var lockedImages = locked.GetProperty("images");

        Assert.Equal(sourceFiles, lockedSources.Keys.Order(StringComparer.Ordinal));
        Assert.All(sourceFiles, f => Assert.Equal(lockedSources[f], FaqImageFiles.Sha256(Path.Combine(FaqImageFiles.Root, f))));
        Assert.Contains($"tools/faq-images/{name}.json", sourceFiles);
        Assert.Contains("tools/faq-images/template.html", sourceFiles);

        // Every image the manifest draws is in the api's folder, as drawn; its lock names those and no other.
        Assert.Equal(
            drawn.Select(i => i.GetProperty("name").GetString()).Order(StringComparer.Ordinal),
            lockedImages.EnumerateObject().Select(i => i.Name).Order(StringComparer.Ordinal));
        Assert.NotEmpty(drawn);
        foreach (var image in drawn)
        {
            var imageName = image.GetProperty("name").GetString()!;
            var lockedImage = lockedImages.GetProperty(imageName);
            var file = Path.Combine(FaqImageFiles.Faq, $"{imageName}.png");
            Assert.Equal(lockedImage.GetProperty("sha256").GetString(), FaqImageFiles.Sha256(file));
            Assert.Equal(image.GetProperty("key").GetString(), lockedImage.GetProperty("key").GetString());
            Assert.Equal((image.GetProperty("width").GetInt32(), image.GetProperty("height").GetInt32()), FaqImageFiles.PngSize(file));
        }
    }

    /// <summary>Every <c>source</c> anywhere in the manifest: its lines', its numbers', its example's, its guide's.</summary>
    private static IEnumerable<string?> Sources(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().SelectMany(p => p.Name == "source" ? [p.Value.GetString()] : Sources(p.Value)),
        JsonValueKind.Array => element.EnumerateArray().SelectMany(Sources),
        _ => [],
    };

    [GeneratedRegex(@"\$\{(?<name>[A-Za-z][A-Za-z0-9]*)(?:\|(?<format>ratio|percent))?\}")]
    private static partial Regex Mark();

    [GeneratedRegex(@"^repo:(?<path>[^:]+):(?<lines>\d+(?:[-,]\d+)*)$")]
    private static partial Regex RepositorySource();
}

/// <summary>Where the FAQ images' sources and the api's copies are, and how they are read.</summary>
internal static class FaqImageFiles
{
    public static readonly string Root = RepositoryRoot();

    public static readonly string Tools = Path.Combine(Root, "tools", "faq-images");

    public static readonly string Faq = Path.Combine(Root, "backend", "src", "Platform.Api", "Dialects", "SimmsJson", "Faq");

    /// <summary>tools/faq-images/<paramref name="name"/>.json.</summary>
    public static JsonElement Manifest(string name) => Read(Path.Combine(Tools, $"{name}.json"));

    /// <summary>A manifest's number, as its images print it.</summary>
    public static long Number(JsonElement manifest, string name) => manifest.GetProperty("numbers").GetProperty(name).GetProperty("value").GetInt64();

    public static JsonElement Read(string file)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(file));
        return document.RootElement.Clone();
    }

    public static string Sha256(string file) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)));

    /// <summary>A PNG's width and height: the IHDR chunk, big-endian, at bytes 16-23 after the signature.</summary>
    public static (int Width, int Height) PngSize(string file)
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
}
