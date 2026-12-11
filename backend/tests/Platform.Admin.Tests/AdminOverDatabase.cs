using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Platform.Infrastructure.Backoffice;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Admin.Tests;

/// <summary>
/// The real admin host (Program.cs) on an in-memory server, connected to a fresh database as backoffice_app like the admin host on the
/// VPS, its clock the one given — so a test and the host count the same business day, and a test moves it. <paramref name="settings"/>: more
/// of the host's configuration (a key a page needs).
/// </summary>
internal sealed class AdminOverDatabase(TestDatabase db, TimeProvider time, IReadOnlyDictionary<string, string?>? settings = null)
    : WebApplicationFactory<Program>
{
    // The key that seals the admins' TOTP secrets: 32 bytes as 64 hex chars, a test's (the real one is in the VPS .env alone).
    private const string TotpKey = "000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f";

    private const string Username = "labadmin";

    private const string Password = "Lab-Admin-Pass-1!";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Platform", PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        builder.UseSetting(BackofficeOptions.TotpKeyConfigKey, TotpKey);
        builder.UseSetting("Platform:PublicOrigin", "https://lab.example");
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services => services.AddSingleton(time));
    }

    /// <summary>
    /// A client signed in the way the panel signs in: the admin is created as the bootstrap creates one, then logs in at /api/admin/login
    /// with its password and the code an authenticator shows for its secret at the host's now; the session cookie rides along after.
    /// </summary>
    public async Task<HttpClient> SignedInAsync(CancellationToken cancellationToken, string username = Username, string role = "superadmin")
    {
        var auth = Services.GetRequiredService<BackofficeAuth>();
        var uri = await auth.CreateAdminAsync(username, Password, "Lab Admin", role, IPAddress.Loopback, cancellationToken);

        // https: the session cookie is Secure (and __Host-), so the client keeps and sends it only to an https origin.
        var client = CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), HandleCookies = true });
        using var login = await client.PostAsJsonAsync(
            "/api/admin/login",
            new { username, password = Password, totp = AuthenticatorCode(uri, time.GetUtcNow()) },
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        // The readable CSRF cookie (AdminHttp.CsrfCookie), as the panel reads it to send its header on every write.
        const string CsrfCookie = "__Host-admin_csrf=";
        Csrf = login.Headers.GetValues("Set-Cookie")
            .Select(cookie => cookie.Split(';')[0])
            .Single(pair => pair.StartsWith(CsrfCookie, StringComparison.Ordinal))[CsrfCookie.Length..];
        return client;
    }

    /// <summary>The CSRF token of the session <see cref="SignedInAsync"/> opened, for the writes' header.</summary>
    public string? Csrf { get; private set; }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await db.DisposeAsync();
    }

    // What an authenticator app shows for the secret of an otpauth:// URI at an instant: RFC 6238 over RFC 4226 — HMAC-SHA1, 30 s, 6 digits.
    private static string AuthenticatorCode(string otpAuthUri, DateTimeOffset at)
    {
        var start = otpAuthUri.IndexOf("secret=", StringComparison.Ordinal) + "secret=".Length;
        var end = otpAuthUri.IndexOf('&', start);
        var secret = Base32(end < 0 ? otpAuthUri[start..] : otpAuthUri[start..end]);

        var counter = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, (long)Math.Floor((at - DateTimeOffset.UnixEpoch) / TimeSpan.FromSeconds(30)));
        // RFC 6238 is defined over HMAC-SHA1, as every authenticator assumes: interoperability, not a hash whose strength is relied on.
#pragma warning disable CA5350 // Do not use weak cryptographic algorithms
        var mac = HMACSHA1.HashData(secret, counter);
#pragma warning restore CA5350
        var value = BinaryPrimitives.ReadInt32BigEndian(mac.AsSpan(mac[^1] & 0x0f, 4)) & 0x7fffffff;
        return (value % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    // RFC 4648 base32, no padding: the alphabet the otpauth:// URI writes its secret in.
    private static byte[] Base32(string text)
    {
        const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bytes = new List<byte>(text.Length * 5 / 8);
        int buffer = 0, bits = 0;
        foreach (var c in text.TrimEnd('='))
        {
            var digit = Alphabet.IndexOf(char.ToUpperInvariant(c), StringComparison.Ordinal);
            Assert.True(digit >= 0, $"'{c}' is not base32");
            buffer = (buffer << 5) | digit;
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                bytes.Add((byte)(buffer >> bits));
                buffer &= (1 << bits) - 1;
            }
        }

        return [.. bytes];
    }
}
