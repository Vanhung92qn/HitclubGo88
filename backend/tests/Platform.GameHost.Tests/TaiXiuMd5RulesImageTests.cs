using System.Text.Json;
using Games.TaiXiu;
using Games.TaiXiu.Md5;
using Microsoft.Extensions.Configuration;
using Platform.GameHost.Games.TaiXiu.Md5;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu MD5's remote FAQ images (docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §11 item 3; step M6): their text and numbers live in
/// tools/faq-images/txmd5.json, tools/faq-images/render.mjs draws them and writes their lock beside them
/// (backend/src/Platform.Api/Dialects/SimmsJson/Faq). Here: every number in them is what the code does — a host without settings —, and
/// the example is a true commitment: a number changed in the code fails. Every line's source and the lock: <see cref="FaqImagesTests"/>.
/// </summary>
public sealed class TaiXiuMd5RulesImageTests
{
    private static readonly JsonElement Manifest = FaqImageFiles.Manifest("txmd5");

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

    private static long Number(string name) => FaqImageFiles.Number(Manifest, name);
}
