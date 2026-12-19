using System.IO;
using System.Net;
using JocysCom.AudioMirror.Network;

namespace JocysCom.AudioMirror.Tests;

/// <summary>
/// Which devices may listen: a one-time code or the access key makes a device known, and only its own key lets it in. Over a server
/// on this PC’s own loopback address, as in <see cref="ListenerServerTests"/>.
/// </summary>
[TestClass]
public class ListenerAccessTests
{
	private readonly ListenerSettings _settings = new() { Port = 29765 + new Random().Next(1000) };
	private ListenerHub _hub = null!;

	[TestInitialize]
	public void Initialize() => Restart();

	[TestCleanup]
	public void Cleanup() => _hub.Dispose();

	/// <summary>The QR code’s code makes one device known: no other can use it after, and the QR code then holds another.</summary>
	[TestMethod]
	public void LetsOneDeviceInWithEachCode()
	{
		var code = TestBrowser.CodeOf(_hub);
		Assert.AreEqual(code, TestBrowser.CodeOf(_hub), "The QR code stays while nobody uses it.");
		var paired = 0;
		_hub.Paired += (s, e) => Interlocked.Increment(ref paired);
		var first = new Device();
		Assert.IsTrue(TestBrowser.Try(_hub, first, ListenerProof.OneTimeCode, code));
		Assert.AreEqual(0, _hub.GetStatus().Length, "It is known now, and does not listen yet.");
		Assert.AreNotEqual(code, TestBrowser.CodeOf(_hub));
		Assert.IsFalse(TestBrowser.Try(_hub, new Device(), ListenerProof.OneTimeCode, code), "Used already.");
		Assert.IsTrue(TestBrowser.Try(_hub, first, ListenerProof.OneTimeCode, code), "The same device may not have heard the answer.");
		Assert.IsFalse(TestBrowser.Try(_hub, new Device { PrivateKey = first.PrivateKey }, ListenerProof.OneTimeCode, code),
			"Not as another device too: Forget on the first would leave it that one.");
		Assert.AreEqual(2, paired);
		Assert.AreEqual(1, _settings.Known.Count);
		Assert.IsTrue(TestBrowser.Try(_hub, first, ListenerProof.OwnKey, ""));
	}

	/// <summary>Nothing that lets a device in is in the QR code for good, and the access key is not in it at all.</summary>
	[TestMethod]
	public void KeepsTheAccessKeyOutOfTheQrCode()
	{
		var link = _hub.JoinLink!;
		StringAssert.StartsWith(link, _hub.Link + "#c=");
		StringAssert.EndsWith(link, "&f=" + _hub.Fingerprint);
		Assert.IsFalse(link.Contains(ListenerKeys.Normalize(_hub.AccessKey)));
		Assert.IsFalse(TestBrowser.Try(_hub, new Device(), ListenerProof.AccessKey, TestBrowser.CodeOf(_hub)), "The code is no key.");
	}

	/// <summary>Codes are renewed while nobody uses them; the last one still works for a while, then no more.</summary>
	[TestMethod]
	public void RenewsCodesAndLetsThemRunOut()
	{
		var now = new DateTime(2026, 1, 1);
		var access = new ListenerAccess(new ListenerSettings(), () => now);
		var device = new Device();
		bool Works(string code) => access.GetSecrets(ListenerProof.OneTimeCode, device.ListenerId, device.PublicKey).Contains(code);
		var first = access.Code;
		now += ListenerAccess.CodeRenewal;
		var second = access.Code;
		Assert.AreNotEqual(first, second);
		Assert.IsTrue(Works(first) && Works(second), "Scanned just before the QR code changed.");
		now += ListenerAccess.CodeLife - ListenerAccess.CodeRenewal;
		Assert.IsFalse(Works(first), "Too old.");
		Assert.IsTrue(Works(second));
		Assert.IsFalse(access.Accept(ListenerProof.OneTimeCode, first, device.ListenerId, device.PublicKey));
	}

	/// <summary>Two devices that scanned the same code at once: the second to finish is refused.</summary>
	[TestMethod]
	public void LetsOnlyOneOfTwoDevicesUseACodeAtOnce()
	{
		var access = new ListenerAccess(new ListenerSettings());
		var code = access.Code;
		var devices = Enumerable.Range(0, 8).Select(_ => new Device()).ToList();
		var accepted = devices.AsParallel().WithDegreeOfParallelism(8)
			.Count(d => access.Accept(ListenerProof.OneTimeCode, code, d.ListenerId, d.PublicKey));
		Assert.AreEqual(1, accepted);
	}

	/// <summary>Knowing a device’s ID and public key, which cross the network, lets nobody in: it takes its private key.</summary>
	[TestMethod]
	public void RefusesADeviceWithAnotherOnesName()
	{
		var known = new Device();
		Assert.IsTrue(TestBrowser.Try(_hub, known, ListenerProof.OneTimeCode, TestBrowser.CodeOf(_hub)));
		using (var thief = TestBrowser.Connect(_hub))
			Assert.IsFalse(thief.Prove(known, ListenerProof.OwnKey, "", _hub.Fingerprint, own: ListenerKeys.NewPrivateKey()));
		var other = new Device { Id = known.Id };
		Assert.IsFalse(TestBrowser.Try(_hub, other, ListenerProof.OwnKey, ""), "Its own key is not the known one.");
		Assert.IsFalse(TestBrowser.Try(_hub, other, ListenerProof.OneTimeCode, TestBrowser.CodeOf(_hub)), "Nor does it take its place.");
		Assert.IsFalse(TestBrowser.Try(_hub, new Device(), ListenerProof.OwnKey, ""), "A device the PC does not know.");
	}

	/// <summary>A known device stays known when Audio Mirror starts again; a forgotten one does not, and the others do.</summary>
	[TestMethod]
	public void ForgetsOneDeviceAlone()
	{
		using var first = TestBrowser.Join(_hub);
		using var second = TestBrowser.Join(_hub);
		_hub.Forget(first.Id);
		for (var i = 0; i < 100 && _hub.GetStatus().Length > 1; i++)
			Thread.Sleep(20);
		Assert.AreEqual(second.Id, _hub.GetStatus().Single().DeviceId, "Only the forgotten one is disconnected.");
		Assert.AreEqual(second.Id, _settings.Known.Single().Id);

		var device = new Device();
		var code = TestBrowser.CodeOf(_hub);
		Assert.IsTrue(TestBrowser.Try(_hub, device, ListenerProof.OneTimeCode, code));
		_hub.Forget(device.ListenerId);
		Assert.IsFalse(TestBrowser.Try(_hub, device, ListenerProof.OneTimeCode, code), "Nor does the code it joined with, which its page holds.");
		Assert.IsTrue(TestBrowser.Try(_hub, device, ListenerProof.OneTimeCode, TestBrowser.CodeOf(_hub)));
		Restart();
		Assert.IsTrue(TestBrowser.Try(_hub, device, ListenerProof.OwnKey, ""), "Known after a restart.");
		_hub.Forget(device.ListenerId);
		Assert.IsFalse(TestBrowser.Try(_hub, device, ListenerProof.OwnKey, ""));
	}

	/// <summary>
	/// A key the user typed makes a device known, typed there as the user wrote it. A new key forgets every device, code and key
	/// from before.
	/// </summary>
	[TestMethod]
	public void ForgetsEveryDeviceWithANewKey()
	{
		var device = new Device();
		var old = ListenerKeys.Normalize(_hub.AccessKey);
		Assert.IsTrue(TestBrowser.Try(_hub, device, ListenerProof.AccessKey, old));
		var code = TestBrowser.CodeOf(_hub);
		_hub.SetKey(ListenerKeys.ParseTyped("Ąžuolas, 42 & co!", out _)!);
		Assert.AreEqual("Ąžuolas, 42 & co!", _hub.AccessKey, "Kept as the user typed it.");
		Assert.IsFalse(TestBrowser.Try(_hub, device, ListenerProof.OwnKey, ""));
		Assert.IsFalse(TestBrowser.Try(_hub, device, ListenerProof.AccessKey, old));
		Assert.IsFalse(TestBrowser.Try(_hub, device, ListenerProof.OneTimeCode, code));
		Assert.IsTrue(TestBrowser.Try(_hub, device, ListenerProof.AccessKey, ListenerKeys.Normalize("ĄžUOLAS,42&CO!")));
		Assert.IsTrue(TestBrowser.Try(_hub, device, ListenerProof.OwnKey, ""));
	}

	/// <summary>
	/// After twenty wrong keys, from whatever addresses, no typed key lets a device in for an hour, not even the right one: nobody gets
	/// through a list of passwords by changing the address. A QR code still lets one in, and a known device still listens.
	/// </summary>
	[TestMethod]
	public void StopsCheckingTypedKeysAfterTwentyWrongOnes()
	{
		var known = new Device();
		Assert.IsTrue(TestBrowser.Try(_hub, known, ListenerProof.OneTimeCode, TestBrowser.CodeOf(_hub)));
		var told = 0;
		_hub.KeysPaused += (s, e) => Interlocked.Increment(ref told);
		for (var i = 0; i < 20; i++)
		{
			Assert.AreEqual(0, told);
			// Five from each address, which is then refused for a while itself.
			Assert.IsFalse(TestBrowser.Try(_hub, new Device(), ListenerProof.AccessKey, "WRONGKEY", from: $"127.0.0.{2 + i / 5}"));
		}
		Assert.AreEqual(1, told, "The user is told.");
		using (var late = TestBrowser.Connect(_hub, from: "127.0.0.9"))
		{
			Assert.IsFalse(late.Prove(new Device(), ListenerProof.AccessKey, ListenerKeys.Normalize(_hub.AccessKey), _hub.Fingerprint));
			Assert.IsTrue(late.KeysPaused, "Its page says why.");
		}
		Assert.IsTrue(TestBrowser.Try(_hub, new Device(), ListenerProof.OneTimeCode, TestBrowser.CodeOf(_hub)));
		Assert.IsTrue(TestBrowser.Try(_hub, known, ListenerProof.OwnKey, ""));
		Assert.AreEqual(1, told);
		_hub.SetKey(ListenerKeys.NewAccessKey());
		Assert.IsTrue(TestBrowser.Try(_hub, known, ListenerProof.AccessKey, ListenerKeys.Normalize(_hub.AccessKey)), "A new key is checked at once.");
	}

	/// <summary>Wrong keys typed now and then stop nothing, and after an hour typed keys are checked again.</summary>
	[TestMethod]
	public void ChecksTypedKeysAgainAfterAnHour()
	{
		var now = new DateTime(2026, 1, 1);
		var access = new ListenerAccess(new ListenerSettings(), () => now);
		var device = new Device();
		bool Checked() => access.GetSecrets(ListenerProof.AccessKey, device.ListenerId, device.PublicKey).Count > 0;
		for (var i = 0; i < 60; i++, now += TimeSpan.FromMinutes(4))
			Assert.IsTrue(access.CountWrongKey() && Checked(), "Fifteen an hour.");
		now += ListenerAccess.KeyPause;
		for (var i = 0; i < ListenerAccess.WrongKeysAllowed; i++)
			Assert.IsTrue(access.CountWrongKey());
		Assert.IsFalse(Checked());
		Assert.IsFalse(access.CountWrongKey(), "Not checked, so it may have been the right one.");
		now += ListenerAccess.KeyPause - TimeSpan.FromMinutes(1);
		Assert.IsFalse(Checked());
		now += TimeSpan.FromMinutes(1);
		Assert.IsTrue(Checked());
	}

	[TestMethod]
	public void TellsAListenerThatAnotherPcAnswered()
	{
		using var listener = TestBrowser.Connect(_hub);
		Assert.ThrowsExactly<InvalidDataException>(() => listener.Prove(new Device(), ListenerProof.OneTimeCode, TestBrowser.CodeOf(_hub),
			ListenerKeys.Fingerprint(new byte[32])), "The PC’s key does not match the fingerprint from the QR code.");
	}

	private void Restart()
	{
		_hub?.Dispose();
		_hub = new ListenerHub(_settings, "JocysCom.AudioMirror.Tests.NoHttps");
		_hub.Start(IPAddress.Loopback);
		Assert.IsNull(_hub.Problem, _hub.Problem);
	}
}
