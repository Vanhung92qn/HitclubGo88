using Platform.Infrastructure.MoneyAdjustments;

namespace Platform.Ledger.Tests.MoneyAdjustments;

/// <summary>The bank catalog (BankCatalog.cs): the invariants the client and the VietQR rely on — no database.</summary>
public sealed class BankCatalogTests
{
    /// <summary>
    /// Every display name's lower case is its key (the client builds the icon URL from name.toLowerCase(), so a name with a space or a
    /// capital that does not fold to the key would ask for the wrong file and hide the whole list). Ids are 1..N and distinct. BINs are
    /// six digits. The default is in the catalog.
    /// </summary>
    [Fact]
    public void The_catalog_holds_its_invariants()
    {
        var all = BankCatalog.All;
        Assert.NotEmpty(all);
        Assert.True(BankCatalog.Has(BankCatalog.DefaultKey));

        Assert.Equal(all.Count, all.Select(b => b.Id).Distinct().Count());
        Assert.Equal(all.Count, all.Select(b => b.Key).Distinct().Count());
        Assert.Equal([.. Enumerable.Range(1, all.Count)], [.. all.Select(b => b.Id).Order()]);

        foreach (var bank in all)
        {
            Assert.Equal(bank.Key, bank.Name.ToLowerInvariant());
            Assert.Matches("^[a-z0-9]{2,40}$", bank.Key);
            Assert.Matches("^[0-9]{6}$", bank.Bin);
            Assert.Same(bank, BankCatalog.OfId(bank.Id));
            Assert.Same(bank, BankCatalog.Of(bank.Key));
        }
    }

    [Fact]
    public void A_key_or_id_off_the_catalog_is_not_found()
    {
        Assert.False(BankCatalog.Has("notabank"));
        Assert.False(BankCatalog.Has(null));
        Assert.Null(BankCatalog.Of("notabank"));
        Assert.Null(BankCatalog.OfId(0));
        Assert.Null(BankCatalog.OfId(9999));
        Assert.Equal("notabank", BankCatalog.DisplayOf("notabank"));
    }

    /// <summary>Every catalog bank's icon is a shipped PNG (deploy/caddy/rs/static/lb_icon_bank_&lt;key&gt;.png): the client lists a bank only when its icon loads.</summary>
    [Fact]
    public void Every_bank_has_a_shipped_icon()
    {
        // From backend/tests/Platform.Ledger.Tests up to the repo root.
        var root = AppContext.BaseDirectory;
        while (root is not null && !Directory.Exists(Path.Combine(root, "deploy", "caddy", "rs", "static")))
        {
            root = Directory.GetParent(root)?.FullName;
        }

        Assert.NotNull(root);
        var icons = Path.Combine(root!, "deploy", "caddy", "rs", "static");
        foreach (var bank in BankCatalog.All)
        {
            var file = Path.Combine(icons, $"lb_icon_bank_{bank.Key}.png");
            Assert.True(File.Exists(file), $"no icon for {bank.Key}: {file}");
            Assert.Equal([0x89, 0x50, 0x4E, 0x47], File.ReadAllBytes(file)[..4]); // a PNG
        }
    }
}
