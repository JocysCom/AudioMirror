using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using JocysCom.AudioMirror.Network;

namespace JocysCom.AudioMirror.Tests;

/// <summary>What a device’s browser keeps: its ID and its own key pair.</summary>
internal sealed class Device
{
	public byte[] Id { get; set; } = ListenerKeys.RandomBytes(16);
	public byte[] PrivateKey { get; set; } = ListenerKeys.NewPrivateKey();
	public byte[] PublicKey => Nacl.ScalarMultBase(PrivateKey);
	public string ListenerId => ListenerSession.IdPrefix + BitConverter.ToString(Id).Replace("-", "").ToLowerInvariant();
}

/// <summary>A listener’s page, as link.js and player.js do it, over a connection to the test’s server.</summary>
internal sealed class TestBrowser : IDisposable
{
	private readonly TcpClient _client;
	private readonly Stream _stream;
	private readonly string _host;
	private readonly bool _secure;
	private byte[] _receiveKey = Array.Empty<byte>();
	private byte[] _sendKey = Array.Empty<byte>();
	private ulong _down;
	private ulong _up;

	private TestBrowser(TcpClient client, Stream stream, string host, bool secure)
	{
		_client = client;
		_stream = stream;
		_host = host;
		_secure = secure;
	}

	public string Id { get; private set; } = "";

	/// <summary>The PC refused this device without checking its key, after too many wrong ones.</summary>
	public bool KeysPaused { get; private set; }

	/// <param name="authority">For HTTPS: the authority the listener installed, and so trusts.</param>
	/// <param name="from">The device’s own address: any of the PC’s own, 127.x.</param>
	public static TestBrowser Connect(ListenerHub hub, X509Certificate2? authority = null, string from = "127.0.0.1")
	{
		var client = new TcpClient(new IPEndPoint(IPAddress.Parse(from), 0));
		client.Connect("127.0.0.1", hub.Port);
		client.ReceiveTimeout = 5000;
		Stream stream = client.GetStream();
		if (authority is not null)
		{
			// The PC’s certificate names its address, as a listener checks; only the authority is new to the listener.
			var ssl = new SslStream(stream, false, (s, certificate, chain, errors)
				=> (errors & SslPolicyErrors.RemoteCertificateNameMismatch) == 0 && IsSignedBy(certificate!, authority));
			ssl.AuthenticateAsClient("127.0.0.1");
			stream = ssl;
		}
		return new TestBrowser(client, stream, $"127.0.0.1:{hub.Port}", authority is not null);
	}

	/// <summary>The answer’s head and body.</summary>
	public string Get(string path, string? host = null)
	{
		Write($"GET {path} HTTP/1.1\r\nHost: {host ?? _host}\r\n\r\n");
		var head = ReadHead();
		var length = System.Text.RegularExpressions.Regex.Match(head, @"Content-Length: (\d+)");
		var body = length.Success ? ReadExactly(int.Parse(length.Groups[1].Value)) ?? Array.Empty<byte>() : Array.Empty<byte>();
		return head + Encoding.UTF8.GetString(body);
	}

	/// <summary>Asks for the WebSocket and returns the answer’s head.</summary>
	public string Upgrade(string? origin = null)
	{
		origin ??= (_secure ? "https://" : "http://") + _host;
		Write($"GET /ws HTTP/1.1\r\nHost: {_host}\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
			+ $"Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\nSec-WebSocket-Version: 13\r\nOrigin: {origin}\r\n"
			+ "User-Agent: Mozilla/5.0 (Linux; Android 14) Chrome/140.0\r\n\r\n");
		return ReadHead();
	}

	private string ReadHead()
	{
		var head = new StringBuilder();
		while (!head.ToString().EndsWith("\r\n\r\n"))
		{
			var b = _stream.ReadByte();
			if (b < 0)
				break;
			head.Append((char)b);
		}
		return head.ToString();
	}

	/// <summary>Opens the WebSocket, says hello as a page of this version of the protocol does, and returns the answer.</summary>
	public byte[]? Greet(int version)
	{
		StringAssert.StartsWith(Upgrade(), "HTTP/1.1 101");
		SendFrame(ListenerSession.Concat(new byte[] { ListenerSession.ClientHello, (byte)version }, new byte[16], new byte[32]));
		return ReceiveFrame();
	}

	/// <summary>Makes a new device known with the QR code’s one-time code, then connects it again to listen.</summary>
	public static TestBrowser Join(ListenerHub hub, X509Certificate2? authority = null)
	{
		var device = new Device();
		using (var pairing = Connect(hub, authority))
			Assert.IsTrue(pairing.Prove(device, ListenerProof.OneTimeCode, CodeOf(hub), hub.Fingerprint), "The code lets the device in.");
		var listener = Connect(hub, authority);
		Assert.IsTrue(listener.Prove(device, ListenerProof.OwnKey, "", hub.Fingerprint), "From then on its own key does.");
		return listener;
	}

	/// <summary>The one-time code in the QR code’s address.</summary>
	public static string CodeOf(ListenerHub hub)
		=> System.Text.RegularExpressions.Regex.Match(hub.JoinLink!, "#c=([A-Za-z0-9_-]{22})&f=").Groups[1].Value;

	/// <summary>One try on a connection of its own.</summary>
	public static bool Try(ListenerHub hub, Device device, ListenerProof proof, string secret, string from = "127.0.0.1")
	{
		using var browser = Connect(hub, from: from);
		return browser.Prove(device, proof, secret, hub.Fingerprint);
	}

	/// <summary>The page’s handshake: true when the PC let the listener in and proved itself.</summary>
	/// <param name="own">The private key to use in place of the device’s own.</param>
	/// <exception cref="InvalidDataException">The PC’s key does not match the fingerprint.</exception>
	public bool Prove(Device device, ListenerProof kind, string text, string fingerprint, byte[]? own = null)
	{
		StringAssert.StartsWith(Upgrade(), "HTTP/1.1 101");
		var fresh = ListenerKeys.NewPrivateKey();
		var freshPublic = Nacl.ScalarMultBase(fresh);
		SendFrame(ListenerSession.Concat(new[] { ListenerSession.ClientHello, ListenerSession.Version, (byte)kind },
			device.Id, device.PublicKey, freshPublic));
		var hello = ReceiveFrame()!;
		Assert.AreEqual(66, hello.Length);
		var pcKey = ListenerSession.Slice(hello, 2, 32);
		var pcFresh = ListenerSession.Slice(hello, 34, 32);
		if (ListenerKeys.Fingerprint(pcKey) != fingerprint)
			throw new InvalidDataException("Another PC answered.");
		byte[] shared;
		using (var hmac = new HMACSHA512(Encoding.UTF8.GetBytes(text)))
			shared = hmac.ComputeHash(ListenerSession.Concat(Encoding.ASCII.GetBytes("AudioMirror 3"), new[] { (byte)kind }, device.Id,
				device.PublicKey, freshPublic, pcKey, pcFresh, Nacl.ScalarMult(fresh, pcFresh), Nacl.ScalarMult(fresh, pcKey),
				Nacl.ScalarMult(own ?? device.PrivateKey, pcFresh)));
		var keys = ListenerSession.Derive(shared, 1);
		var proofs = ListenerSession.Derive(shared, 2);
		SendFrame(ListenerSession.Concat(new[] { ListenerSession.ClientProof }, ListenerSession.Slice(proofs, 0, 32)));
		var proof = ReceiveFrame()!;
		if (proof[0] == ListenerSession.Refused)
		{
			KeysPaused = proof[1] != 0;
			return false;
		}
		CollectionAssert.AreEqual(ListenerSession.Slice(proofs, 32, 32), ListenerSession.Slice(proof, 1, 32));
		_receiveKey = ListenerSession.Slice(keys, 0, 32);
		_sendKey = ListenerSession.Slice(keys, 32, 32);
		Id = device.ListenerId;
		return true;
	}

	public byte[] ReceiveSealed()
	{
		var message = ReceiveFrame()!;
		Assert.AreEqual(ListenerSession.Sealed, message[0]);
		return Nacl.SecretBoxOpen(ListenerSession.Slice(message, 1, message.Length - 1), ListenerSession.Nonce(_down++), _receiveKey)
			?? throw new InvalidDataException("Did not open.");
	}

	/// <param name="needed">The delay that would have been just enough since the last report, in milliseconds.</param>
	public void SendStatus(int bufferMilliseconds, int dropouts, bool playing, int needed = HiccupMeter.NothingCame)
	{
		var status = new byte[] { ListenerSession.StatusMessage, (byte)bufferMilliseconds, (byte)(bufferMilliseconds >> 8),
			(byte)dropouts, (byte)(dropouts >> 8), (byte)(dropouts >> 16), (byte)(dropouts >> 24), (byte)(playing ? 1 : 0),
			(byte)needed, (byte)(needed >> 8) };
		SendFrame(ListenerSession.Concat(new[] { ListenerSession.Sealed }, Nacl.SecretBox(status, ListenerSession.Nonce(_up++), _sendKey)));
	}

	public void Dispose()
	{
		_stream.Dispose();
		_client.Close();
	}

	private static bool IsSignedBy(X509Certificate certificate, X509Certificate2 authority)
	{
		using var chain = new X509Chain();
		chain.ChainPolicy.ExtraStore.Add(authority);
		chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
		chain.ChainPolicy.VerificationFlags = X509VerificationFlags.AllowUnknownCertificateAuthority;
		var built = chain.Build(new X509Certificate2(certificate));
		return built && chain.ChainElements[chain.ChainElements.Count - 1].Certificate.Thumbprint == authority.Thumbprint;
	}

	private void Write(string text)
	{
		var bytes = Encoding.ASCII.GetBytes(text);
		_stream.Write(bytes, 0, bytes.Length);
		_stream.Flush();
	}

	/// <summary>A client’s frame, masked as a browser masks it.</summary>
	internal static IEnumerable<byte> Frame(int opcode, byte[] payload, bool final)
	{
		var mask = new byte[] { 0x12, 0x34, 0x56, 0x78 };
		var head = new List<byte> { (byte)((final ? 0x80 : 0) | opcode) };
		if (payload.Length < 126)
			head.Add((byte)(0x80 | payload.Length));
		else if (payload.Length <= 0xFFFF)
			head.AddRange(new byte[] { 0x80 | 126, (byte)(payload.Length >> 8), (byte)payload.Length });
		else
			head.AddRange(new byte[] { 0x80 | 127, 0, 0, 0, 0, (byte)(payload.Length >> 24), (byte)(payload.Length >> 16), (byte)(payload.Length >> 8), (byte)payload.Length });
		head.AddRange(mask);
		return head.Concat(payload.Select((b, i) => (byte)(b ^ mask[i & 3])));
	}

	private void SendFrame(byte[] payload)
	{
		var frame = Frame(0x2, payload, final: true).ToArray();
		_stream.Write(frame, 0, frame.Length);
		_stream.Flush();
	}

	/// <summary>A server’s frame: unmasked. Null when the server closed the connection.</summary>
	private byte[]? ReceiveFrame()
	{
		var head = ReadExactly(2);
		if (head is null || (head[0] & 0x0F) == 0x8)
			return null;
		var length = head[1] & 0x7F;
		if (length == 126)
		{
			var extended = ReadExactly(2)!;
			length = extended[0] << 8 | extended[1];
		}
		return ReadExactly(length);
	}

	private byte[]? ReadExactly(int count)
	{
		var buffer = new byte[count];
		var read = 0;
		while (read < count)
		{
			var n = _stream.Read(buffer, read, count - read);
			if (n == 0)
				return null;
			read += n;
		}
		return buffer;
	}
}
