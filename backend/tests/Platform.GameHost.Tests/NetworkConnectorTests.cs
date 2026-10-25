using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Platform.LoadGen;

namespace Platform.GameHost.Tests;

/// <summary>
/// The load generator trusts the staging stack's own CA, and nothing else beyond the system store: a certificate is
/// accepted when its only fault is an unknown root and it chains to THAT CA — never with a name mismatch, never from
/// another CA (a check that accepted everything would hide a TLS failure the browser would see).
/// </summary>
public sealed class NetworkConnectorTests
{
    [Fact]
    public void A_certificate_issued_by_the_staging_ca_is_accepted_when_only_its_root_is_unknown()
    {
        using var root = CreateRoot("Staging CA");
        using var leaf = Issue(root, "staging.platform.internal");

        Assert.True(NetworkConnector.ChainsTo(root, leaf, presented: null, SslPolicyErrors.RemoteCertificateChainErrors));
    }

    [Fact]
    public void A_certificate_from_another_ca_is_refused()
    {
        using var staging = CreateRoot("Staging CA");
        using var other = CreateRoot("Other CA");
        using var leaf = Issue(other, "staging.platform.internal");

        Assert.False(NetworkConnector.ChainsTo(staging, leaf, presented: null, SslPolicyErrors.RemoteCertificateChainErrors));
    }

    [Fact]
    public void A_name_mismatch_is_never_forgiven_even_from_the_staging_ca()
    {
        using var root = CreateRoot("Staging CA");
        using var leaf = Issue(root, "staging.platform.internal");

        Assert.False(NetworkConnector.ChainsTo(
            root, leaf, presented: null, SslPolicyErrors.RemoteCertificateChainErrors | SslPolicyErrors.RemoteCertificateNameMismatch));
        Assert.False(NetworkConnector.ChainsTo(root, leaf, presented: null, SslPolicyErrors.RemoteCertificateNameMismatch));
    }

    [Fact]
    public void No_certificate_is_refused_and_a_certificate_the_system_trusts_passes()
    {
        using var root = CreateRoot("Staging CA");
        using var leaf = Issue(root, "staging.platform.internal");

        Assert.False(NetworkConnector.ChainsTo(root, null, presented: null, SslPolicyErrors.RemoteCertificateNotAvailable));
        Assert.True(NetworkConnector.ChainsTo(root, leaf, presented: null, SslPolicyErrors.None));
    }

    [Fact]
    public void The_staging_root_loads_from_its_pem_file_which_holds_no_private_key()
    {
        // Caddy's root.crt (deploy/scripts/stage.sh copies it out): the certificate alone, as the load generator reads it.
        using var root = CreateRoot("Staging CA");
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, root.ExportCertificatePem());

            using var loaded = NetworkConnector.LoadTrustedRoot(path);

            Assert.Equal(root.Thumbprint, loaded.Thumbprint);
            Assert.False(loaded.HasPrivateKey);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static X509Certificate2 CreateRoot(string name)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: true, hasPathLengthConstraint: false, 0, critical: true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, critical: true));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
    }

    private static X509Certificate2 Issue(X509Certificate2 issuer, string host)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={host}", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(host);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(certificateAuthority: false, hasPathLengthConstraint: false, 0, critical: true));
        using var issued = request.Create(issuer, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(7), RandomNumberGenerator.GetBytes(8));
        return issued.CopyWithPrivateKey(key);
    }
}
