namespace Platform.Architecture.Tests;

/// <summary>Project-level dependency rules (CLAUDE.md section 8). Each rule is mutation-tested.</summary>
public sealed class DependencyRulesTests
{
    private static readonly string[] HostProjects =
    [
        "src/Platform.Api/Platform.Api.csproj",
        "src/Platform.Admin/Platform.Admin.csproj",
        "src/Platform.GameHost/Platform.GameHost.csproj",
        "src/Platform.Worker/Platform.Worker.csproj",
        "src/Platform.Migrator/Platform.Migrator.csproj",
        // Not a host, but an entry point under the same rule: it may use the platform, never another entry point.
        "src/Platform.LoadGen/Platform.LoadGen.csproj",
    ];

    private static readonly string[] AllowedForHosts = ["Platform.Core", "Platform.Infrastructure", "Platform.Protocol", "Games.TaiXiu", "Games.TienLen", "Games.SamLoc", "Games.MauBinh", "Games.Lieng", "Games.Phom", "Games.Poker", "Games.XiTo", "Games.Catte", "Games.CaoRua"];

    /// <summary>A game's pure rules (CLAUDE.md section 8): no I/O, no clock, no randomness of their own.</summary>
    private static readonly string[] GameRuleProjects =
    [
        "src/Games.TaiXiu/Games.TaiXiu.csproj",
        "src/Games.TienLen/Games.TienLen.csproj",
        "src/Games.Sicbo/Games.Sicbo.csproj",
        "src/Games.BauCua/Games.BauCua.csproj",
        "src/Games.XocDia/Games.XocDia.csproj",
        "src/Games.SamLoc/Games.SamLoc.csproj",
        "src/Games.MauBinh/Games.MauBinh.csproj",
        "src/Games.Lieng/Games.Lieng.csproj",
        "src/Games.Phom/Games.Phom.csproj",
        "src/Games.Baccarat/Games.Baccarat.csproj",
        "src/Games.Roulette/Games.Roulette.csproj",
        "src/Games.Keno/Games.Keno.csproj",
        "src/Games.RongHo/Games.RongHo.csproj",
        "src/Games.Aviator/Games.Aviator.csproj",
        "src/Games.LoDe/Games.LoDe.csproj",
        "src/Games.Poker/Games.Poker.csproj",
        "src/Games.XiTo/Games.XiTo.csproj",
        "src/Games.Slots/Games.Slots.csproj",
        "src/Games.TrenDuoi/Games.TrenDuoi.csproj",
        "src/Games.XiDach/Games.XiDach.csproj",
        "src/Games.BanCa/Games.BanCa.csproj",
        "src/Games.Volta/Games.Volta.csproj",
        "src/Games.Catte/Games.Catte.csproj",
        "src/Games.BatMon/Games.BatMon.csproj",
        "src/Games.CaoRua/Games.CaoRua.csproj",
        "src/Games.TamHoa/Games.TamHoa.csproj",
        "src/Games.HacHong/Games.HacHong.csproj",
        "src/Games.NumberGame/Games.NumberGame.csproj",
        "src/Games.RussianRoulette/Games.RussianRoulette.csproj",
        "src/Games.LongTu/Games.LongTu.csproj",
        "src/Games.Plinko/Games.Plinko.csproj",
        "src/Games.DaoVang/Games.DaoVang.csproj",
    ];

    [Fact]
    public void Core_depends_on_nothing()
    {
        var core = ProjectFile.Load("src/Platform.Core/Platform.Core.csproj");

        Assert.Empty(core.ProjectReferences);
        Assert.Empty(core.PackageReferences);
        Assert.Empty(core.FrameworkReferences);
    }

    /// <summary>
    /// Persistence wraps the domain — money (Core) and the games' pure rules — and nothing else: a game's store applies its
    /// rules inside the transaction that writes their result (docs/THIET-KE-P5.md §8).
    /// </summary>
    [Fact]
    public void Infrastructure_depends_only_on_the_domain()
    {
        var infrastructure = ProjectFile.Load("src/Platform.Infrastructure/Platform.Infrastructure.csproj");
        var domain = GameRuleProjects.Select(Path.GetFileNameWithoutExtension).Append("Platform.Core").ToList();

        Assert.Contains("Platform.Core", infrastructure.ProjectReferences);
        Assert.All(infrastructure.ProjectReferences, name => Assert.Contains(name, domain));
    }

    /// <summary>
    /// The wire format alone: the game host and the tools that speak to it (load generator) share it, so it must not drag
    /// the database or the domain along.
    /// </summary>
    [Fact]
    public void Protocol_depends_on_no_project_and_only_on_the_messagepack_package()
    {
        var protocol = ProjectFile.Load("src/Platform.Protocol/Platform.Protocol.csproj");

        Assert.Empty(protocol.ProjectReferences);
        Assert.Equal(["MessagePack"], protocol.PackageReferences);
        Assert.Empty(protocol.FrameworkReferences);
    }

    /// <summary>The rules of a game use the domain's money types and nothing else: no package, no framework, no database.</summary>
    [Fact]
    public void Game_rules_depend_only_on_core()
    {
        foreach (var path in GameRuleProjects)
        {
            var rules = ProjectFile.Load(path);

            Assert.Equal(["Platform.Core"], rules.ProjectReferences);
            Assert.Empty(rules.PackageReferences);
            Assert.Empty(rules.FrameworkReferences);
        }
    }

    [Fact]
    public void Hosts_never_reference_each_other()
    {
        foreach (var path in HostProjects)
        {
            var host = ProjectFile.Load(path);
            Assert.All(host.ProjectReferences, name => Assert.Contains(name, AllowedForHosts));
        }
    }

    /// <summary>
    /// A new project must get an explicit rule; otherwise it would silently escape every check above.
    /// </summary>
    [Fact]
    public void Every_source_project_is_covered_by_a_rule()
    {
        var covered = HostProjects
            .Concat(GameRuleProjects)
            .Append("src/Platform.Core/Platform.Core.csproj")
            .Append("src/Platform.Infrastructure/Platform.Infrastructure.csproj")
            .Append("src/Platform.Protocol/Platform.Protocol.csproj")
            .Select(p => Path.GetFileNameWithoutExtension(p))
            .Order(StringComparer.Ordinal)
            .ToList();

        var actual = Directory
            .EnumerateFiles(Path.Combine(RepositoryLayout.BackendRoot, "src"), "*.csproj", SearchOption.AllDirectories)
            .Select(p => Path.GetFileNameWithoutExtension(p))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(covered, actual);
    }
}
