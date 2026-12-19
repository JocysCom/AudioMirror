using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using JocysCom.AudioMirror.Audio;
using JocysCom.AudioMirror.Network;
using JocysCom.ClassLibrary.Controls.Themes;

namespace JocysCom.AudioMirror.Tests;

/// <summary>
/// The web server and the listener protocol, end to end: a test listener, written in TestBrowser as the page does it in link.js and player.js,
/// joins a server on this PC’s own loopback address, which no other device can reach and Windows’ firewall does not ask
/// about. The HTTPS keys are made under a name of the test’s own in Windows’ key store and deleted after. No sound device is
/// used.
/// </summary>
[TestClass]
public class ListenerServerTests
{
	private static readonly CoreAudio.WaveFormatExtensible StereoFloat = new()
	{
		FormatTag = CoreAudio.WAVE_FORMAT_IEEE_FLOAT, Channels = 2, SamplesPerSec = 48000, BitsPerSample = 32, BlockAlign = 8,
	};

	private ListenerSettings _settings = new();
	private ListenerHub? _hub;
	private string _keyName = "";

	[TestInitialize]
	public void Initialize()
	{
		_keyName = "JocysCom.AudioMirror.Tests." + Guid.NewGuid().ToString("N");
		// A port of its own, so the test never meets a running Audio Mirror.
		_settings = new ListenerSettings { Port = 28765 + new Random().Next(1000) };
	}

	[TestCleanup]
	public void Cleanup()
	{
		_hub?.Dispose();
		if (_settings.Https)
			ListenerCertificates.DeleteKeys(_keyName);
	}

	[TestMethod]
	public void LetsAListenerInAndSendsItTheSound()
	{
		var hub = Start();
		using (var page = TestBrowser.Connect(hub))
		{
			StringAssert.Contains(page.Get("/"), "Device (browser) at 127.0.0.1", "Its name in the list.");
			StringAssert.Contains(page.Get("/player.js"), "audioMirrorLink");
			StringAssert.Contains(page.Get("/link.js"), "hmacSha512");
			StringAssert.Contains(page.Get("/awake.webm"), "video/webm");
			StringAssert.Contains(page.Get("/awake.mp4"), "video/mp4");
		}
		using var listener = TestBrowser.Join(hub);
		var config = listener.ReceiveSealed();
		Assert.AreEqual(ListenerSession.ConfigMessage, config[0]);
		Assert.AreEqual(0, config[7], "A listener the window has not yet seen stays silent.");
		hub.SetChoice(listener.Id, true, 40);
		config = listener.ReceiveSealed();
		Assert.AreEqual(1, config[7], "The window let it play.");
		Assert.AreEqual(40, config[5] | config[6] << 8, "With the window's delay.");
		Assert.AreEqual(48000, BitConverter.ToInt32(config, 1));
		hub.SetFormat(StereoFloat);
		var samples = new float[] { 0.5f, -0.5f, 1.5f, -1f };
		var pinned = GCHandle.Alloc(samples, GCHandleType.Pinned);
		try
		{
			hub.Write(pinned.AddrOfPinnedObject(), 2, silent: false, resumed: false);
			hub.Write(pinned.AddrOfPinnedObject(), 2, silent: true, resumed: false);
		}
		finally
		{
			pinned.Free();
		}
		var audio = listener.ReceiveSealed();
		Assert.AreEqual(ListenerSession.AudioMessage, audio[0]);
		Assert.AreEqual(ListenerSession.StartFlag, audio[1], "The first packet after the window's choice starts playing afresh.");
		var expected = new short[] { 16384, -16384, short.MaxValue, -short.MaxValue };
		for (var i = 0; i < expected.Length; i++)
			Assert.AreEqual(expected[i], BitConverter.ToInt16(audio, ListenerSession.AudioHead + 2 * i), 1, $"Sample {i}, clipped to the 16-bit range.");
		var after = listener.ReceiveSealed();
		Assert.AreEqual(0, after[1], "The next packet follows it.");
		Assert.AreEqual(BitConverter.ToUInt32(audio, 2) + 2, BitConverter.ToUInt32(after, 2), "Its place is 2 frames later.");
		Assert.IsNull(hub.GetStatus().Single().Problem, "A new listener has a few seconds to send its first report.");
		listener.SendStatus(bufferMilliseconds: 0, dropouts: 0, playing: false);
		WaitFor(() => hub.GetStatus().Single() is { Problem: not null, IsWaiting: true });
		Assert.AreEqual(ListenerSession.AnswerMessage, listener.ReceiveSealed().Single(), "The answer shows the page that the PC is there.");
		listener.SendStatus(bufferMilliseconds: 81, dropouts: 3, playing: true);
		WaitFor(() => hub.GetStatus().Any(s => s is { BufferMilliseconds: 81, Dropouts: 3, Problem: null, IsWaiting: false }));
		Assert.AreEqual(ListenerSession.AnswerMessage, listener.ReceiveSealed().Single());
		// A source with another rate: the listener is told it, with the window’s choice.
		hub.SetFormat(StereoFloat with { SamplesPerSec = 44100 });
		config = listener.ReceiveSealed();
		Assert.AreEqual((ListenerSession.ConfigMessage, 44100, 40, (byte)1),
			(config[0], BitConverter.ToInt32(config, 1), config[5] | config[6] << 8, config[7]));
	}

	/// <summary>Films have their speech in the centre channel: a listener hears it on both sides, though it gets stereo.</summary>
	[TestMethod]
	public void SendsAllChannelsOfASurroundSource()
	{
		var hub = Start();
		using var listener = TestBrowser.Join(hub);
		listener.ReceiveSealed();
		hub.SetChoice(listener.Id, true, 0);
		listener.ReceiveSealed();
		hub.SetFormat(StereoFloat with { Channels = 6, BlockAlign = 24, FormatTag = CoreAudio.WAVE_FORMAT_EXTENSIBLE,
			SubFormat = CoreAudio.KSDATAFORMAT_SUBTYPE_IEEE_FLOAT, ChannelMask = 0x3F });
		// One frame with sound in the centre alone, then one with sound in the back left channel alone.
		var samples = GCHandle.Alloc(new float[] { 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 1, 0 }, GCHandleType.Pinned);
		try
		{
			hub.Write(samples.AddrOfPinnedObject(), 2, silent: false, resumed: false);
		}
		finally
		{
			samples.Free();
		}
		var audio = listener.ReceiveSealed();
		Assert.AreEqual(ListenerSession.AudioHead + 2 * 4, audio.Length, "Two frames of 16-bit stereo.");
		var played = Enumerable.Range(0, 4).Select(i => BitConverter.ToInt16(audio, ListenerSession.AudioHead + 2 * i) / 32767.0).ToArray();
		Assert.AreEqual(0.222, played[0], 0.001, "The centre, on the left.");
		Assert.AreEqual(0.222, played[1], 0.001, "The centre, on the right.");
		Assert.AreEqual(0.268, played[2], 0.001, "The back left, mostly on the left.");
		Assert.AreEqual(0.164, played[3], 0.001, "The back left, less on the right.");
	}

	/// <summary>
	/// The chirps that measure one listener’s lag reach that listener alone, in place of the source’s sound: the other plays on, and
	/// neither loses its place.
	/// </summary>
	[TestMethod]
	public void PulsesReachTheMeasuredListenerAlone()
	{
		var hub = Start();
		using var measured = TestBrowser.Join(hub);
		using var other = TestBrowser.Join(hub);
		foreach (var listener in new[] { measured, other })
		{
			listener.ReceiveSealed();
			hub.SetChoice(listener.Id, true, 0);
			listener.ReceiveSealed();
		}
		hub.SetFormat(StereoFloat);
		var music = GCHandle.Alloc(new[] { 0.25f, 0.25f }, GCHandleType.Pinned);
		var pulses = GCHandle.Alloc(new[] { 0.5f, 0.5f }, GCHandleType.Pinned);
		try
		{
			hub.Write(music.AddrOfPinnedObject(), 1, silent: false, resumed: false, measured.Id, pulses.AddrOfPinnedObject());
			// Where the pulses go is not known yet.
			hub.Write(music.AddrOfPinnedObject(), 1, silent: false, resumed: false, measured.Id, IntPtr.Zero);
			// The source plays nothing, and the pulses still play.
			hub.Write(IntPtr.Zero, 1, silent: true, resumed: false, measured.Id, pulses.AddrOfPinnedObject());
			hub.Write(music.AddrOfPinnedObject(), 1, silent: false, resumed: false);
		}
		finally
		{
			music.Free();
			pulses.Free();
		}
		CollectionAssert.AreEqual(new[] { 16384, 0, 16384, 8192 }, Receive(measured));
		CollectionAssert.AreEqual(new[] { 8192, 8192, 0, 8192 }, Receive(other));

		// The first sample of each packet, each of which follows the one before.
		static int[] Receive(TestBrowser listener)
		{
			var packets = Enumerable.Range(0, 4).Select(_ => listener.ReceiveSealed()).ToList();
			var first = BitConverter.ToUInt32(packets[0], 2);
			CollectionAssert.AreEqual(new[] { first, first + 1, first + 2, first + 3 }, packets.Select(p => BitConverter.ToUInt32(p, 2)).ToArray());
			return packets.Select(p => (int)BitConverter.ToInt16(p, ListenerSession.AudioHead)).ToArray();
		}
	}

	/// <summary>
	/// A page loaded again plays on with the status and the delay it had, even before the window has seen it: the lag window, which
	/// may be open, holds every delay still.
	/// </summary>
	[TestMethod]
	public void APageLoadedAgainPlaysOnWithItsDelay()
	{
		var hub = Start();
		var device = new Device();
		Assert.IsTrue(TestBrowser.Try(hub, device, ListenerProof.OneTimeCode, TestBrowser.CodeOf(hub)));
		using (var before = TestBrowser.Connect(hub))
		{
			Assert.IsTrue(before.Prove(device, ListenerProof.OwnKey, "", hub.Fingerprint));
			before.ReceiveSealed();
			hub.SetChoice(device.ListenerId, true, 150);
			Assert.AreEqual(1, before.ReceiveSealed()[7]);
		}
		WaitFor(() => hub.GetStatus().Length == 0);
		using var after = TestBrowser.Connect(hub);
		Assert.IsTrue(after.Prove(device, ListenerProof.OwnKey, "", hub.Fingerprint));
		var config = after.ReceiveSealed();
		Assert.AreEqual(1, config[7], "It plays.");
		Assert.AreEqual(150, config[5] | config[6] << 8, "With its delay.");
	}

	/// <summary>
	/// A listener whose sound keeps coming too late asks for the delay that would have kept it whole, and gets it from the window,
	/// as a phone does whose Wi-Fi waits for its Bluetooth.
	/// </summary>
	[TestMethod]
	public void AsksForADelayForAListenerThatKeepsRunningOutOfSound()
	{
		var hub = Start();
		using var listener = TestBrowser.Join(hub);
		hub.SetChoice(listener.Id, true, 0);
		// The first seconds of playing, which count for nothing, and three more.
		for (var i = 1; i <= HiccupMeter.StartReports + 3; i++)
			listener.SendStatus(bufferMilliseconds: 80, dropouts: i, playing: true, needed: i > HiccupMeter.StartReports ? 130 : 300);
		WaitFor(() => hub.GetStatus().Any(s => s.Dropouts == HiccupMeter.StartReports + 3));
		Assert.AreEqual(150, hub.GetStatus().Single().LeastDelayMilliseconds, "A little more than the 130 ms it needed.");
		hub.SetChoice(listener.Id, true, 150);
		Assert.AreEqual(0, hub.GetStatus().Single().LeastDelayMilliseconds, "Its new delay will do.");
	}

	/// <summary>A page left open since another version of Audio Mirror is told so, to say it instead of trying again for ever.</summary>
	[TestMethod]
	public void TellsAPageOfAnotherVersionWhichVersionThisIs()
	{
		var hub = Start();
		using var listener = TestBrowser.Connect(hub);
		CollectionAssert.AreEqual(new[] { ListenerSession.ServerHello, ListenerSession.Version }, listener.Greet(ListenerSession.Version - 1));
		Assert.AreEqual(0, hub.GetStatus().Length, "And it is not let in.");
	}

	/// <summary>A device whose connection was open already when the user stopped listening is not let in any more.</summary>
	[TestMethod]
	public void LetsNobodyInOnceListeningHasStopped()
	{
		var hub = Start();
		using var late = TestBrowser.Connect(hub);
		StringAssert.StartsWith(late.Get("/"), "HTTP/1.1 200", "Its connection is open.");
		hub.Stop();
		byte[]? answer = null;
		try
		{
			// The PC would answer this greeting, as the test above shows.
			answer = late.Greet(ListenerSession.Version - 1);
		}
		catch (IOException)
		{
			// The PC closed the connection before it read the greeting.
		}
		Assert.IsNull(answer, "The PC says nothing more.");
	}

	/// <summary>
	/// A listener too slow for its sound loses the oldest of it. If playing was to start afresh there, it does with the next packet
	/// the listener gets.
	/// </summary>
	[TestMethod]
	public void StartsAfreshAfterALostStart()
	{
		var session = new ListenerSession(new WebSocket(Stream.Null), IPAddress.Loopback, "");
		var first = ListenerSession.NewAudioMessage(0, 1);
		session.EnqueueAudio(first);
		Assert.AreEqual(ListenerSession.StartFlag, session.NextMessage()![1], "The first packet a listener gets.");
		Assert.AreEqual(0, first[1], "Other listeners share the message, so it stays as it was.");
		// The source plays on after a pause, and more sound comes than waits for a slow listener.
		var resumed = ListenerSession.NewAudioMessage(1, 1);
		resumed[1] = ListenerSession.StartFlag;
		session.EnqueueAudio(resumed);
		for (uint place = 2; place < 100; place++)
			session.EnqueueAudio(ListenerSession.NewAudioMessage(place, 1));
		var next = session.NextMessage()!;
		Assert.IsTrue(BitConverter.ToUInt32(next, 2) > 1, "The packet that was to start it is lost.");
		Assert.AreEqual(ListenerSession.StartFlag, next[1], "This one does in its place.");
		Assert.AreEqual(0, session.NextMessage()![1], "The one after it follows on.");
	}

	/// <summary>A web page that points a name of its own at this PC, or connects from another origin, gets nothing.</summary>
	[TestMethod]
	public void RefusesRequestsForOtherNamesAndOrigins()
	{
		var hub = Start();
		using (var listener = TestBrowser.Connect(hub))
			StringAssert.StartsWith(listener.Get("/", host: "evil.example"), "HTTP/1.1 400");
		using (var listener = TestBrowser.Connect(hub))
			StringAssert.StartsWith(listener.Upgrade(origin: "http://evil.example"), "HTTP/1.1 403");
		using (var listener = TestBrowser.Connect(hub))
			StringAssert.StartsWith(listener.Get("/settings.xml"), "HTTP/1.1 404", "Nothing else is served.");
	}

	/// <summary>The browser’s tab shows the program’s icon and full name, also on the page that only installs the certificate.</summary>
	[TestMethod]
	[DataRow(false)]
	[DataRow(true)]
	public void TheTabShowsTheIconAndTheName(bool https)
	{
		_settings.Https = https;
		var hub = Start();
		using var page = TestBrowser.Connect(hub);
		var text = page.Get("/");
		Assert.AreEqual(https, text.Contains("Download the certificate"), "Over plain HTTP.");
		StringAssert.Contains(text, "<title>Jocys.com Audio Mirror</title>");
		StringAssert.Contains(text, "<link rel=\"icon\" href=\"/favicon.ico\">");
		using var program = typeof(ListenerServer).Assembly.GetManifestResourceStream("JocysCom.AudioMirror.App.ico")!;
		StringAssert.Contains(page.Get("/favicon.ico"), $"Content-Type: image/x-icon\r\nContent-Length: {program.Length}\r\n");
	}

	/// <summary>The page follows the theme chosen on the Options tab: dark or light on every device, or on System as each is set.</summary>
	[TestMethod]
	public void SendsThePageInTheChosenTheme()
	{
		StringAssert.Contains(ListenerServer.Page(ThemeType.Auto, ""), "<style media=\"(prefers-color-scheme: dark)\">");
		StringAssert.Contains(ListenerServer.Page(ThemeType.Dark, ""), "<style media=\"all\">");
		StringAssert.Contains(ListenerServer.Page(ThemeType.Light, ""), "<style media=\"not all\">");
	}

	[TestMethod]
	public void ServesHttpsWithItsOwnAuthority()
	{
		_settings.Https = true;
		var hub = Start();
		Assert.AreEqual(95, hub.AuthorityFingerprint.Length, "SHA-256, 32 bytes with colons.");
		var file = new Uri(hub.AuthorityLink!).AbsolutePath;
		Assert.AreEqual("/JocysComAudioMirror.crt", file, "The second QR code’s address.");
		using (var plain = TestBrowser.Connect(hub))
		{
			StringAssert.Contains(plain.Get("/"), $"<a href=\"{file}\">Download the certificate</a>", "Over plain HTTP only how to install the authority.");
			StringAssert.StartsWith(plain.Upgrade(origin: $"http://127.0.0.1:{hub.Port}"), "HTTP/1.1 404", "No sound over plain HTTP.");
		}
		var authority = new X509Certificate2(Convert.FromBase64String(_settings.Authority));
		using (var sha1 = SHA1.Create())
			Assert.AreEqual(BitConverter.ToString(sha1.ComputeHash(authority.RawData)).Replace("-", "").ToLowerInvariant(),
				hub.AuthorityThumbprint, "SHA-1, as Windows’ certificate window writes it under Details.");
		using (var plain = TestBrowser.Connect(hub))
		{
			var download = plain.Get(file);
			StringAssert.Contains(download, "application/x-x509-ca-cert");
			StringAssert.Contains(download, "filename=\"JocysComAudioMirror.crt\"", "The device saves it under that name too.");
		}
		using (var page = TestBrowser.Connect(hub, authority))
			StringAssert.Contains(page.Get("/"), "id=\"listenButton\"");
		// The same handshake inside HTTPS.
		using var listener = TestBrowser.Join(hub, authority);
	}

	/// <summary>
	/// The authority vouches only for local network addresses and the PC itself, and for no name, so a device that trusts it
	/// trusts it for no website: the Name Constraints extension (RFC 5280), byte for byte. Windows’ own chain check, which the
	/// HTTPS test above uses, does not apply limits written in a root it does not trust, so they are checked here as written.
	/// </summary>
	[TestMethod]
	public void TheAuthorityVouchesOnlyForLocalAddresses()
	{
		_settings.Https = true;
		Start();
		var authority = new X509Certificate2(Convert.FromBase64String(_settings.Authority));
		var constraints = authority.Extensions["2.5.29.30"];
		Assert.IsNotNull(constraints);
		Assert.IsTrue(constraints!.Critical);
		var expected = "30 49 A0 47"
			+ " 30 0A 87 08 0A 00 00 00 FF 00 00 00"
			+ " 30 0A 87 08 AC 10 00 00 FF F0 00 00"
			+ " 30 0A 87 08 C0 A8 00 00 FF FF 00 00"
			+ " 30 0A 87 08 A9 FE 00 00 FF FF 00 00"
			+ " 30 0A 87 08 7F 00 00 00 FF 00 00 00"
			+ " 30 09 82 07 69 6E 76 61 6C 69 64";
		Assert.AreEqual(expected, BitConverter.ToString(constraints.RawData).Replace('-', ' '));
		Assert.AreEqual("1.3.6.1.5.5.7.3.1", authority.Extensions.OfType<X509EnhancedKeyUsageExtension>().Single().EnhancedKeyUsages
			.Cast<Oid>().Single().Value, "Only for pages: Windows would let it vouch for programs too.");
		// The PC’s certificate names no host, only addresses, which the limits cover.
		using var server = new ListenerCertificates(_keyName, _settings.Authority).CreateServerCertificate(IPAddress.Loopback);
		Assert.AreEqual("CN=Audio Mirror", server.Subject);
	}

	/// <summary>
	/// A saved authority with other limits is never shown to devices, though signed with Audio Mirror’s own key, which any
	/// program of the Windows user can use: a new one is made, with the limits.
	/// </summary>
	[TestMethod]
	public void MakesANewAuthorityForOneWithOtherLimits()
	{
		_settings.Https = true;
		var limits = new ListenerCertificates(_keyName, "").Authority.Extensions["2.5.29.30"]!.RawData;
		using var key = CngKey.Open(_keyName + ".Authority");
		using var rsa = new RSACng(key);
		var request = new CertificateRequest("CN=Jocys.com Audio Mirror on PC", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
		request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
		request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
		// Critical too, but only the PC’s own addresses: 127.0.0.0/8.
		request.CertificateExtensions.Add(new X509Extension("2.5.29.30",
			new byte[] { 0x30, 0x0E, 0xA0, 0x0C, 0x30, 0x0A, 0x87, 0x08, 127, 0, 0, 0, 255, 0, 0, 0 }, true));
		using var other = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(365));
		var loaded = new ListenerCertificates(_keyName, Convert.ToBase64String(other.RawData)).Authority;
		Assert.IsFalse(loaded.RawData.SequenceEqual(other.RawData), "The other one is not used.");
		CollectionAssert.AreEqual(limits, loaded.Extensions["2.5.29.30"]!.RawData);
	}

	/// <summary>
	/// The authority carries the full program name and the PC’s, and is kept between starts; one with the older name, otherwise
	/// as good, is replaced.
	/// </summary>
	[TestMethod]
	public void ReplacesAnAuthorityWithTheOlderName()
	{
		_settings.Https = true;
		var made = new ListenerCertificates(_keyName, "");
		Assert.AreEqual("CN=Jocys.com Audio Mirror on " + Environment.MachineName, made.Authority.Subject);
		Assert.AreEqual(made.AuthorityText, new ListenerCertificates(_keyName, made.AuthorityText).AuthorityText, "Kept.");
		using var key = CngKey.Open(_keyName + ".Authority");
		using var rsa = new RSACng(key);
		var request = new CertificateRequest("CN=Audio Mirror on PC", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
		foreach (var extension in made.Authority.Extensions)
			request.CertificateExtensions.Add(extension);
		using var older = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(365));
		var loaded = new ListenerCertificates(_keyName, Convert.ToBase64String(older.RawData)).Authority;
		Assert.AreEqual(made.Authority.Subject, loaded.Subject);
	}

	/// <summary>One device holds at most eight connections at a time, so one without the key cannot take them all.</summary>
	[TestMethod]
	public void RefusesANinthConnectionFromOneAddress()
	{
		var hub = Start();
		var open = Enumerable.Range(0, 8).Select(_ => new TcpClient("127.0.0.1", hub.Port)).ToList();
		try
		{
			using var ninth = new TcpClient("127.0.0.1", hub.Port);
			ninth.ReceiveTimeout = 3000;
			Assert.AreEqual(0, ninth.GetStream().Read(new byte[1], 0, 1), "Closed at once.");
		}
		finally
		{
			open.ForEach(c => c.Close());
		}
	}

	/// <summary>Five wrong keys in a minute: the address is refused for a while, even with the right key.</summary>
	[TestMethod]
	public void RefusesAnAddressAfterFiveWrongKeys()
	{
		var hub = Start();
		for (var i = 0; i < 5; i++)
		{
			Assert.IsFalse(TestBrowser.Try(hub, new Device(), ListenerProof.AccessKey, "WRONGKEY"));
		}
		// The server counts the last failure once the connection has ended.
		Thread.Sleep(300);
		using var refused = new TcpClient("127.0.0.1", hub.Port);
		refused.ReceiveTimeout = 3000;
		Assert.AreEqual(0, refused.GetStream().Read(new byte[1], 0, 1), "Refused at once.");
	}

	/// <summary>
	/// The saved port keeps the page’s address the same between runs: it moves on only while another program holds it, and stays when
	/// every port tried is held, to be tried first again next time.
	/// </summary>
	[TestMethod]
	public void MovesToTheNextPortOnlyWhenItListens()
	{
		var held = HoldTenPorts();
		var saved = _settings.Port;
		try
		{
			_hub = new ListenerHub(_settings, _keyName);
			_hub.Start(IPAddress.Loopback);
			Assert.IsNotNull(_hub.Problem, "Every port tried is held.");
			Assert.AreEqual(saved, _settings.Port, "The saved port stays.");
			_hub.Stop();
			Assert.IsNull(_hub.Problem, "Told not to listen, it has no problem.");
			held.Skip(1).ToList().ForEach(l => l.Stop());
			_hub.Start(IPAddress.Loopback);
			Assert.IsNull(_hub.Problem, _hub.Problem);
			Assert.AreEqual(saved + 1, _settings.Port, "Saved where it listens.");
		}
		finally
		{
			held.ForEach(l => l.Stop());
		}
	}

	/// <summary>
	/// Holds the settings’ port and the nine after it. While another test listens on one of them, the settings move on to the next
	/// ten.
	/// </summary>
	private List<TcpListener> HoldTenPorts()
	{
		while (true)
		{
			var held = Enumerable.Range(_settings.Port, 10).Select(port => new TcpListener(IPAddress.Loopback, port)).ToList();
			try
			{
				held.ForEach(l => l.Start());
				return held;
			}
			catch (SocketException)
			{
				held.ForEach(l => l.Stop());
				_settings.Port += 10;
			}
		}
	}

	/// <summary>A listener’s row names the device and the browser, as the browser describes itself: any device can listen.</summary>
	[TestMethod]
	[DataRow("Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36",
		"Android (Chrome)")]
	[DataRow("Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Mobile/15E148 "
		+ "Safari/604.1", "iPhone (Safari)")]
	[DataRow("Mozilla/5.0 (X11; CrOS x86_64 14541.0.0) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36",
		"Chromebook (Chrome)")]
	[DataRow("Mozilla/5.0 (X11; Linux x86_64; rv:133.0) Gecko/20100101 Firefox/133.0", "Linux (Firefox)")]
	[DataRow("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36 "
		+ "Edg/131.0.0.0", "Windows (Edge)")]
	[DataRow("", "Device (browser)")]
	public void NamesTheDeviceAndTheBrowser(string userAgent, string name)
		=> Assert.AreEqual(name, ListenerSession.DescribeDevice(userAgent));

	private ListenerHub Start()
	{
		_hub = new ListenerHub(_settings, _keyName);
		_hub.Start(IPAddress.Loopback);
		Assert.IsNull(_hub.Problem, _hub.Problem);
		return _hub;
	}

	private static void WaitFor(Func<bool> condition)
	{
		for (var i = 0; i < 100 && !condition(); i++)
			Thread.Sleep(20);
		Assert.IsTrue(condition());
	}
}
