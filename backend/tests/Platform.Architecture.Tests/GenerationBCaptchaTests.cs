using System.Text.RegularExpressions;

namespace Platform.Architecture.Tests;

/// <summary>
/// No way past the generation-B captcha in production code (docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.7: no flag, no fixed answer, no test
/// path; a test reads the answer from its own database). A switch that skips it would be off by default, so no test of the flows would
/// ever see it; this one reads the code instead:
/// <list type="bullet">
/// <item>the generation-B REST reads no setting but the portal's origin, and nothing of its environment — nor do the captcha's
/// store, its random and its painter, outside that folder: there is nothing to turn the captcha off with;</item>
/// <item>login and sign-up each ask the captcha before the password sign-in or the sign-up.</item>
/// </list>
/// </summary>
public sealed partial class GenerationBCaptchaTests
{
    private const string Folder = "backend/src/Platform.Api/Dialects/SimmsJson";

    /// <summary>The captcha's own code outside the folder: its store (the answer, its use) and its alphabet, random and painter.</summary>
    private const string StoreFile = "backend/src/Platform.Infrastructure/Identity/CaptchaStore.cs";

    private const string CoreFolder = "backend/src/Platform.Core/Identity";

    [Fact]
    public void The_generation_b_rest_reads_no_setting_but_its_origin_and_nothing_of_its_environment()
    {
        var root = RepositoryLayout.RepositoryRoot;
        var sources = Directory.EnumerateFiles(Path.Combine(root, Folder), "*.cs")
            .Append(Path.Combine(root, StoreFile))
            .Concat(Directory.EnumerateFiles(Path.Combine(root, CoreFolder), "Captcha*.cs"))
            .Select(file => (Path: RepositoryLayout.Relative(file), Code: File.ReadAllText(file)))
            .ToList();

        // It saw the code: the REST and the one setting it reads, the store, the painter.
        Assert.Contains(sources, source => source.Path.EndsWith("/SimmsJsonRest.cs", StringComparison.Ordinal));
        Assert.Contains(sources, source => source.Path == StoreFile);
        Assert.Contains(sources, source => source.Path == CoreFolder + "/CaptchaPainter.cs");
        var settings = sources.SelectMany(source => SettingRead().Matches(source.Code).Select(read => $"{source.Path}: {read.Value}")).ToList();
        Assert.Equal(["backend/src/Platform.Api/Dialects/SimmsJson/SimmsJsonRest.cs: Configuration[PublicOrigin.ConfigurationKey]"], settings);

        var other = sources
            .SelectMany(source => OtherSource().Matches(source.Code).Select(found => $"{source.Path}: {found.Value}"))
            .ToList();
        Assert.True(other.Count == 0, "The generation-B REST or its captcha reads a setting or its environment:\n" + string.Join('\n', other));
    }

    [Theory]
    [InlineData("LoginAsync", "identity.SignInAsync(")]
    [InlineData("RegisterAsync", "identity.SignUpAsync(")]
    public void Login_and_sign_up_ask_the_captcha_first(string method, string signIn)
    {
        var code = File.ReadAllText(Path.Combine(RepositoryLayout.RepositoryRoot, Folder, "SimmsJsonRest.cs"));
        var start = code.IndexOf($"private static async Task<object> {method}(", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{method} was not found.");
        var end = code.IndexOf("private static", start + 1, StringComparison.Ordinal);
        var body = code[start..end];

        var captcha = body.IndexOf("await CaptchaRefusalAsync(http, form, ct) is { } refused", StringComparison.Ordinal);
        var refusedFirst = body.IndexOf("return refused;", StringComparison.Ordinal);
        var signs = body.IndexOf(signIn, StringComparison.Ordinal);
        Assert.True(captcha > 0 && refusedFirst > captcha && signs > refusedFirst, $"{method} does not ask the captcha before {signIn}.");
    }

    /// <summary>A read of a setting: <c>Configuration[…]</c>.</summary>
    [GeneratedRegex(@"Configuration\[[^\]]*\]", RegexOptions.CultureInvariant)]
    private static partial Regex SettingRead();

    /// <summary>Any other way to a setting or the environment.</summary>
    [GeneratedRegex(
        @"\bIConfiguration\b|\bGetValue\s*<|\bGetSection\s*\(|\bIOptions\w*\b|\bEnvironment\.\w+|\bIHostEnvironment\b|\bIWebHostEnvironment\b|\bIsDevelopment\b|\bGetConnectionString\b",
        RegexOptions.CultureInvariant)]
    private static partial Regex OtherSource();
}
