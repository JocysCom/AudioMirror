using System.IO;
using JocysCom.AudioMirror.Network;

namespace JocysCom.AudioMirror.Tests;

/// <summary>The access key, the PC’s fingerprint, and the WebSocket framing listeners talk through. Nothing here uses the network.</summary>
[TestClass]
public class ListenerKeysTests
{
	[TestMethod]
	public void MakesKeysInGroupsOfFive()
	{
		var key = ListenerKeys.NewAccessKey();
		StringAssert.Matches(key, new System.Text.RegularExpressions.Regex("^([0-9A-HJKMNP-TV-Z]{5}-){5}[0-9A-HJKMNP-TV-Z]$"));
		Assert.AreNotEqual(key, ListenerKeys.NewAccessKey(), "Every key is new.");
		Assert.AreEqual(26, ListenerKeys.Normalize(key).Length);
	}

	/// <summary>
	/// Every key is made anew, not from the time, a count or the key before: none comes twice, and at each place in it every symbol
	/// comes as often as any other.
	/// </summary>
	[TestMethod]
	public void MakesEveryKeyFromRandomSymbols()
	{
		var keys = Enumerable.Range(0, 20_000).Select(_ => ListenerKeys.Normalize(ListenerKeys.NewAccessKey())).ToList();
		Assert.AreEqual(keys.Count, keys.Distinct().Count());
		for (var place = 0; place < 26; place++)
		{
			var counts = keys.GroupBy(k => k[place]).ToDictionary(g => g.Key, g => g.Count());
			Assert.AreEqual(32, counts.Count);
			// 625 each, give or take seven times the standard deviation.
			foreach (var pair in counts)
				Assert.AreEqual(625, pair.Value, 175, $"{pair.Key} at {place}.");
		}
	}

	/// <summary>A key typed on a device works however it was written: the page normalizes it the same way.</summary>
	[TestMethod]
	public void ReadsATypedKeyAsTheSameKey()
	{
		Assert.AreEqual("011ABC", ListenerKeys.Normalize(" o-i l abc "), "O is 0, I and L are 1, case and dashes do not count.");
		Assert.AreEqual("ABCDEFGHJK", ListenerKeys.Normalize("abcde-fghjk"));
		Assert.AreEqual("PA$$W0RD!U", ListenerKeys.Normalize("pa$$ word!u"), "Signs and U count, as in any password.");
		Assert.AreEqual("ĄžU01AS", ListenerKeys.Normalize("Ąžuolas"), "Letters beyond a to z keep their case: the page and .NET agree on no other capitals.");
		Assert.AreEqual(ListenerKeys.Normalize("e\u0301"), ListenerKeys.Normalize("\u00e9"), "An accent typed apart or with its letter is the same.");
	}

	/// <summary>A password of the user’s own is kept as typed, without the spaces round it; a key Audio Mirror made is one too.</summary>
	[TestMethod]
	public void TakesAPasswordOfTheUsersOwn()
	{
		Assert.AreEqual("Sunny day, 42!", ListenerKeys.ParseTyped("  Sunny day, 42!  ", out var problem));
		Assert.IsNull(problem);
		var key = ListenerKeys.NewAccessKey();
		Assert.AreEqual(key, ListenerKeys.ParseTyped(key, out _));
		Assert.IsNotNull(ListenerKeys.ParseTyped("12345678", out _), "Weak, but the user's to choose: the strength shows it.");
		Assert.IsNotNull(ListenerKeys.ParseTyped(new string('x', ListenerKeys.LongestKey), out _));
		Assert.IsNull(ListenerKeys.ParseTyped("abcdefgh\ud800", out problem));
		StringAssert.Contains(problem, "half of a character");
	}

	/// <summary>A typed key that cannot be one says why.</summary>
	[TestMethod]
	[DataRow("short", "too short")]
	[DataRow("- - - - - - - - -", "too short")]
	[DataRow("abcdefghijklmnopqrstuvwxyz0123456", "too long")]
	[DataRow("abc\u0001defghij", "control characters")]
	public void RefusesATypedKeyThatIsNotOne(string text, string reason)
	{
		Assert.IsNull(ListenerKeys.ParseTyped(text, out var problem));
		StringAssert.Contains(problem, reason);
	}

	/// <summary>
	/// The strength meter: a key Audio Mirror makes is strong. Repeats, steps, the commonest passwords, and words, names and years
	/// with a sign added, as people make them, are weak, however many kinds of characters they mix.
	/// </summary>
	[TestMethod]
	public void RatesHowHardAKeyIsToGuess()
	{
		for (var i = 0; i < 10_000; i++)
		{
			var key = ListenerKeys.NewAccessKey();
			Assert.IsTrue(ListenerKeys.Strength(key) >= ListenerKeys.StrongBits, key);
		}
		foreach (var weak in new[]
		{
			"aaaaaaaa", "12345678", "abcdefgh", "Password123!", "p@ssw0rd2024", "qwerty12", "audiomirror", "Summer2025!", "Liverpool2024!",
			"Christmas2025!", "Jonathan1985!", "Žalgiris2026!", "1qaz2wsx3edc", "1q2w3e4r5t6y",
		})
			Assert.IsTrue(ListenerKeys.Strength(weak) < ListenerKeys.FairBits, $"{weak}: {ListenerKeys.Strength(weak)}");
		foreach (var fair in new[] { "correct horse battery staple", "Xk7!Xk7!Xk7!" })
			Assert.AreEqual(50, ListenerKeys.Strength(fair), 10, fair);
		Assert.IsTrue(ListenerKeys.Strength("X7#kp!9vQ2") >= ListenerKeys.StrongBits);
		Assert.AreEqual(0, ListenerKeys.Strength(""));
	}

	[TestMethod]
	public void GivesTheFingerprintTheQrCodeCarries()
	{
		var fingerprint = ListenerKeys.Fingerprint(new byte[32]);
		Assert.AreEqual(22, fingerprint.Length, "16 bytes in URL-safe base 64 without padding.");
		StringAssert.Matches(fingerprint, new System.Text.RegularExpressions.Regex("^[A-Za-z0-9_-]+$"));
	}

	[TestMethod]
	public void KeepsSecretsForTheWindowsUser()
	{
		var secret = ListenerKeys.RandomBytes(32);
		var text = ListenerKeys.Protect(secret);
		CollectionAssert.AreEqual(secret, ListenerKeys.Unprotect(text));
		Assert.IsNull(ListenerKeys.Unprotect(""), "No secret yet.");
		Assert.IsNull(ListenerKeys.Unprotect(Convert.ToBase64String(new byte[64])), "Not encrypted for this user: a new one is made.");
	}

	[TestMethod]
	public void ReadsABrowsersMaskedFrames()
	{
		var payload = Enumerable.Range(0, 300).Select(i => (byte)i).ToArray();
		var input = new MemoryStream(TestBrowser.Frame(0x2, payload, final: true).Concat(TestBrowser.Frame(0x9, new byte[] { 7 }, final: true))
			.Concat(TestBrowser.Frame(0x2, new byte[] { 1, 2 }, final: false)).Concat(TestBrowser.Frame(0x0, new byte[] { 3 }, final: true)).ToArray());
		var output = new MemoryStream();
		using var socket = new WebSocket(new Pipe(input, output));
		CollectionAssert.AreEqual(payload, socket.Receive(), "A message longer than 125 bytes.");
		CollectionAssert.AreEqual(new byte[] { 1, 2, 3 }, socket.Receive(), "A message in two frames, after a ping.");
		CollectionAssert.AreEqual(new byte[] { 0x8A, 1, 7 }, output.ToArray(), "The ping is answered with a pong.");
		Assert.IsNull(socket.Receive(), "The connection ended.");
	}

	[TestMethod]
	public void RefusesFramesABrowserWouldNotSend()
	{
		var unmasked = new byte[] { 0x82, 1, 5 };
		Assert.ThrowsExactly<InvalidDataException>(() => new WebSocket(new Pipe(new MemoryStream(unmasked), new MemoryStream())).Receive());
		var text = TestBrowser.Frame(0x1, new byte[] { 65 }, final: true).ToArray();
		Assert.ThrowsExactly<InvalidDataException>(() => new WebSocket(new Pipe(new MemoryStream(text), new MemoryStream())).Receive());
		var large = TestBrowser.Frame(0x2, new byte[WebSocket.MaxMessage + 1], final: true).ToArray();
		Assert.ThrowsExactly<InvalidDataException>(() => new WebSocket(new Pipe(new MemoryStream(large), new MemoryStream())).Receive());
	}

	/// <summary>
	/// A message’s second frame claiming a length near the 64-bit limit: added to the first frame’s length, it once wrapped round
	/// below the limit, and the program ended. Anyone on the network could send it, without the key.
	/// </summary>
	[TestMethod]
	public void RefusesAFrameLengthThatWouldWrapRound()
	{
		var first = TestBrowser.Frame(0x2, new byte[] { 0x41 }, final: false);
		var huge = new byte[] { 0x80, 0xFF, 0x7F, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0, 0, 0, 0 };
		var input = new MemoryStream(first.Concat(huge).ToArray());
		Assert.ThrowsExactly<InvalidDataException>(() => new WebSocket(new Pipe(input, new MemoryStream())).Receive());
	}

	[TestMethod]
	public void SendsFramesOfEverySize()
	{
		foreach (var (length, header) in new[] { (125, 2), (126, 4), (65535, 4), (65536, 10) })
		{
			var output = new MemoryStream();
			new WebSocket(new Pipe(new MemoryStream(), output)).Send(new byte[length]);
			var frame = output.ToArray();
			Assert.AreEqual(header + length, frame.Length, $"{length} bytes.");
			Assert.AreEqual(0x82, frame[0]);
		}
	}

	[TestMethod]
	public void AnswersTheUpgradeAsRfc6455Shows()
		=> Assert.AreEqual("s3pPLMBiTxaQ9kYGzzhZRbK+xOo=", WebSocket.AcceptKey("dGhlIHNhbXBsZSBub25jZQ=="));

	/// <summary>A connection made of two streams: what the listener sent, and what the PC writes back.</summary>
	private sealed class Pipe : Stream
	{
		private readonly Stream _input;
		private readonly Stream _output;

		public Pipe(Stream input, Stream output)
		{
			_input = input;
			_output = output;
		}

		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => true;
		public override long Length => throw new NotSupportedException();
		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
		public override int Read(byte[] buffer, int offset, int count) => _input.Read(buffer, offset, count);
		public override void Write(byte[] buffer, int offset, int count) => _output.Write(buffer, offset, count);
		public override void Flush() { }
		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
		public override void SetLength(long value) => throw new NotSupportedException();
	}
}
