using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace JocysCom.AudioMirror.Network;

/// <summary>
/// The certificates for HTTPS. No public authority signs a certificate for a local address such as 192.168.1.20, so Audio
/// Mirror is its own authority: a device installs the authority’s certificate once, and then trusts the certificate Audio
/// Mirror gives itself for the PC’s addresses. Both private keys stay in Windows’ key store for the Windows user, which never
/// lets them out, not even to Audio Mirror: a copy of the settings file cannot sign anything.
/// </summary>
internal sealed class ListenerCertificates
{
	private const int KeySize = 2048;

	/// <summary>What the authority’s name starts with, before the PC’s name: how people find it among a device’s certificates.</summary>
	private const string AuthorityName = "CN=Jocys.com Audio Mirror on ";

	/// <summary>The PC’s own certificate is renewed at every start, well within the 825 days iPhones accept.</summary>
	private static readonly TimeSpan ServerLifetime = TimeSpan.FromDays(397);

	private static readonly TimeSpan AuthorityLifetime = TimeSpan.FromDays(3650);

	private readonly string _authorityKeyName;
	private readonly string _serverKeyName;

	/// <param name="keyName">The start of the names of the two keys in Windows’ key store.</param>
	/// <param name="authority">The authority’s certificate as the settings keep it, base 64; empty for a new one.</param>
	public ListenerCertificates(string keyName, string authority)
	{
		_authorityKeyName = keyName + ".Authority";
		_serverKeyName = keyName + ".Server";
		Authority = LoadAuthority(authority) ?? CreateAuthority();
	}

	/// <summary>The authority’s certificate, without its private key: what devices install.</summary>
	public X509Certificate2 Authority { get; }

	/// <summary>The authority’s certificate as the settings keep it.</summary>
	public string AuthorityText => Convert.ToBase64String(Authority.RawData);

	/// <summary>The authority’s SHA-256 fingerprint, as devices show it, for checking that a device installed this one.</summary>
	public string AuthorityFingerprint
	{
		get
		{
			using var sha = SHA256.Create();
			return BitConverter.ToString(sha.ComputeHash(Authority.RawData)).Replace('-', ':');
		}
	}

	/// <summary>The authority’s SHA-1 thumbprint as Windows writes it, which is all that Windows’ certificate window shows.</summary>
	public string AuthorityThumbprint => Authority.Thumbprint.ToLowerInvariant();

	/// <summary>A new certificate for the PC’s address, signed by the authority, with its private key.</summary>
	public X509Certificate2 CreateServerCertificate(IPAddress address)
	{
		using var serverKey = OpenOrCreateKey(_serverKeyName);
		using var serverRsa = new RSACng(serverKey);
		// The address goes in the alternative names, which browsers check. A common name that is no host name keeps checkers that
		// read it as one away from the authority’s name limits.
		var request = new CertificateRequest("CN=Audio Mirror", serverRsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
		var names = new SubjectAlternativeNameBuilder();
		names.AddIpAddress(address);
		request.CertificateExtensions.Add(names.Build());
		request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
		request.CertificateExtensions.Add(new X509KeyUsageExtension(
			X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
		request.CertificateExtensions.Add(ForServersAlone());
		request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
		request.CertificateExtensions.Add(AuthorityKeyIdentifier());
		// Random, and positive, as a certificate’s serial number has to be.
		var serial = ListenerKeys.RandomBytes(16);
		serial[0] &= 0x7F;
		// Within the authority’s own dates, which a PC clock set back since it was made may be before.
		var now = DateTimeOffset.UtcNow;
		var notBefore = now.AddDays(-1);
		if (notBefore < Authority.NotBefore.ToUniversalTime())
			notBefore = Authority.NotBefore.ToUniversalTime();
		var notAfter = now + ServerLifetime;
		if (notAfter > Authority.NotAfter.ToUniversalTime())
			notAfter = Authority.NotAfter.ToUniversalTime();
		using var authorityKey = CngKey.Open(_authorityKeyName);
		using var authorityRsa = new RSACng(authorityKey);
		using var signer = Authority.CopyWithPrivateKey(authorityRsa);
		using var certificate = request.Create(signer, notBefore, notAfter, serial);
		return certificate.CopyWithPrivateKey(serverRsa);
	}

	/// <summary>Deletes both keys from Windows’ key store: the tests use it to leave nothing behind.</summary>
	/// <param name="keyName">The start of the keys’ names, as the certificates were made with.</param>
	public static void DeleteKeys(string keyName)
	{
		foreach (var name in new[] { keyName + ".Authority", keyName + ".Server" })
		{
			if (CngKey.Exists(name))
				CngKey.Open(name).Delete();
		}
	}

	/// <summary>
	/// The saved authority, when its key is still in Windows’ key store and it is one Audio Mirror made: with this name and these
	/// name limits. One with the older name, “Audio Mirror on”, is replaced, and devices install the new one.
	/// Any program of the Windows user can sign with the key, so a certificate in the settings with other limits, or none, is
	/// never shown to devices: a new authority is made instead.
	/// </summary>
	private X509Certificate2? LoadAuthority(string text)
	{
		if (string.IsNullOrEmpty(text) || !CngKey.Exists(_authorityKeyName))
			return null;
		try
		{
			var certificate = new X509Certificate2(Convert.FromBase64String(text));
			if (!certificate.Subject.StartsWith(AuthorityName, StringComparison.Ordinal)
				|| certificate.Extensions[NameConstraintsOid] is not { Critical: true } limits
				|| !limits.RawData.SequenceEqual(NameConstraints().RawData)
				|| !certificate.Extensions.OfType<X509SubjectKeyIdentifierExtension>().Any())
				return null;
			using var key = CngKey.Open(_authorityKeyName);
			using var rsa = new RSACng(key);
			var saved = certificate.GetRSAPublicKey()!.ExportParameters(false);
			var stored = rsa.ExportParameters(false);
			// A certificate made with another key, as after the key was removed, is useless: a new one is made.
			return saved.Modulus.SequenceEqual(stored.Modulus) && certificate.NotAfter > DateTime.Now.AddDays(30) ? certificate : null;
		}
		catch (Exception ex) when (ex is FormatException || ex is CryptographicException)
		{
			return null;
		}
	}

	private X509Certificate2 CreateAuthority()
	{
		// A new key too: devices may still trust the old certificate, without the name limits, and its key must sign nothing more.
		if (CngKey.Exists(_authorityKeyName))
			CngKey.Open(_authorityKeyName).Delete();
		using var key = OpenOrCreateKey(_authorityKeyName);
		using var rsa = new RSACng(key);
		var request = new CertificateRequest(AuthorityName + Environment.MachineName, rsa, HashAlgorithmName.SHA256,
			RSASignaturePadding.Pkcs1);
		request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
		request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
		// Windows would otherwise trust it for programs’ signatures too. One made before this limit stays in use, so that no device has
		// to install another.
		request.CertificateExtensions.Add(ForServersAlone());
		request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
		request.CertificateExtensions.Add(NameConstraints());
		var now = DateTimeOffset.UtcNow;
		using var withKey = request.CreateSelfSigned(now.AddDays(-1), now + AuthorityLifetime);
		return new X509Certificate2(withKey.RawData);
	}

	/// <summary>The Extended Key Usage extension that allows server authentication, as for HTTPS, and nothing else.</summary>
	private static X509Extension ForServersAlone()
		=> new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false);

	/// <summary>
	/// The Authority Key Identifier extension, which .NET Framework has no builder for: the authority’s Subject Key Identifier,
	/// so that a device finds the authority that signed the PC’s certificate at once.
	/// </summary>
	private X509Extension AuthorityKeyIdentifier()
	{
		var subjectKey = Authority.Extensions.OfType<X509SubjectKeyIdentifierExtension>().First().SubjectKeyIdentifier;
		var id = Enumerable.Range(0, subjectKey.Length / 2).Select(i => Convert.ToByte(subjectKey.Substring(i * 2, 2), 16)).ToArray();
		// SEQUENCE { [0] keyIdentifier }
		return new X509Extension("2.5.29.35", Der(0x30, Der(0x80, id)), false);
	}

	/// <summary>
	/// The Name Constraints extension (RFC 5280), which .NET Framework has no builder for either: the authority vouches only for
	/// addresses on local networks and for the PC itself, and for no name, as a name nothing has is the only one permitted. A
	/// device that trusts it then trusts it for no website by name, even if malware on this PC used the authority’s key.
	/// </summary>
	private static X509Extension NameConstraints()
	{
		// iPAddress subtrees: each an IPv4 address and its mask, the local networks’ and the PC’s own.
		var ranges = LocalNetwork.Ipv4Ranges.Append(new byte[] { 127, 0, 0, 0, 255, 0, 0, 0 });
		var subtrees = ranges.SelectMany(range => Der(0x30, Der(0x87, range)))
			.Concat(Der(0x30, Der(0x82, System.Text.Encoding.ASCII.GetBytes("invalid"))));
		// SEQUENCE { [0] permittedSubtrees }, critical, as RFC 5280 asks.
		return new X509Extension(NameConstraintsOid, Der(0x30, Der(0xA0, subtrees.ToArray())), true);
	}

	private const string NameConstraintsOid = "2.5.29.30";

	/// <summary>One DER element: its tag, its length, which is under 128 bytes for every element here, and its contents.</summary>
	private static byte[] Der(byte tag, byte[] contents) => new[] { tag, (byte)contents.Length }.Concat(contents).ToArray();

	/// <summary>A key in Windows’ key store for the Windows user, which Windows never lets out.</summary>
	private static CngKey OpenOrCreateKey(string name)
	{
		if (CngKey.Exists(name))
			return CngKey.Open(name);
		var parameters = new CngKeyCreationParameters
		{
			ExportPolicy = CngExportPolicies.None,
			KeyUsage = CngKeyUsages.AllUsages,
		};
		parameters.Parameters.Add(new CngProperty("Length", BitConverter.GetBytes(KeySize), CngPropertyOptions.None));
		return CngKey.Create(CngAlgorithm.Rsa, name, parameters);
	}
}
