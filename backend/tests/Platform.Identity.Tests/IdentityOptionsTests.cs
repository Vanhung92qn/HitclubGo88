using Microsoft.Extensions.Configuration;
using Platform.Infrastructure.Identity;

namespace Platform.Identity.Tests;

/// <summary>The sign-up grant is read once at startup; a value the ledger could not live with stops the host there.</summary>
public sealed class IdentityOptionsTests
{
    [Theory]
    [InlineData("1", true)]
    [InlineData("10000000", true)]
    [InlineData("1000000000", true)]
    [InlineData("1000000001", false)]
    // Accepted before review round 1: the first sign-up would mint every coin coin_issuance can ever issue.
    [InlineData("9007199254740991", false)]
    [InlineData("0", false)]
    [InlineData("-5", false)]
    [InlineData("1e6", false)]
    [InlineData("", false)]
    public void The_sign_up_grant_must_leave_room_for_millions_of_sign_ups(string value, bool accepted)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [IdentityOptions.SignupGrantKey] = value })
            .Build();

        var read = Record.Exception(() => IdentityOptions.FromConfiguration(configuration));

        Assert.Equal(accepted, read is null);
    }

    [Theory]
    [InlineData(null, true)]   // missing: open — staging and tests register freely
    [InlineData("", true)]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData("false", false)]
    [InlineData("False", false)]
    public void Registration_is_open_unless_turned_off(string? value, bool open)
    {
        var settings = new Dictionary<string, string?> { [IdentityOptions.SignupGrantKey] = "10000000" };
        if (value is not null)
        {
            settings[IdentityOptions.RegistrationOpenKey] = value;
        }

        var options = IdentityOptions.FromConfiguration(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());

        Assert.Equal(open, options.RegistrationOpen);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("yes")]
    [InlineData("nope")]
    public void A_registration_flag_that_is_neither_true_nor_false_stops_the_host(string value)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [IdentityOptions.SignupGrantKey] = "10000000",
                [IdentityOptions.RegistrationOpenKey] = value,
            })
            .Build();

        Assert.Throws<InvalidOperationException>(() => IdentityOptions.FromConfiguration(configuration));
    }
}
