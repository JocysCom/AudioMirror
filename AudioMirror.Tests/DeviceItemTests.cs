using System.Windows;
using JocysCom.AudioMirror.Audio;

namespace JocysCom.AudioMirror.Tests;

[TestClass]
public class DeviceItemTests
{
	/// <summary>The source stays the source until another device takes its place: its row offers only whether anyone hears it.</summary>
	[TestMethod]
	public void TheSourceOffersOnlySourceAndSilent()
	{
		var item = new DeviceItem("id", "Headset Earphone (BT Dongle)", DeviceStatus.Source, 0);
		Assert.IsTrue(item.IsSource);
		CollectionAssert.AreEqual(new[] { DeviceStatus.Source, DeviceStatus.Silent }, item.Choices.ToArray());
		var silent = new DeviceItem("id", "CABLE Input (VB-Audio Virtual Cable)", DeviceStatus.Silent, 0);
		Assert.IsTrue(silent.IsSource, "A silent source is the source all the same.");
		CollectionAssert.AreEqual(new[] { DeviceStatus.Source, DeviceStatus.Silent }, silent.Choices.ToArray());
	}

	/// <summary>Any device can become the source, heard or silent.</summary>
	[TestMethod]
	public void OtherDevicesOfferEveryStatus()
	{
		var item = new DeviceItem("id", "Speakers (USB Transmitter)", DeviceStatus.Disabled, 0);
		Assert.IsFalse(item.IsSource);
		CollectionAssert.AreEqual(new[] { DeviceStatus.Source, DeviceStatus.Silent, DeviceStatus.Enabled, DeviceStatus.Disabled },
			item.Choices.ToArray());
	}

	[TestMethod]
	public void ShowsWhatTheCopyIsDoing()
	{
		var item = new DeviceItem("id", "Speakers", DeviceStatus.Enabled, 0);
		item.ShowStatus(new TargetStatus { Playing = true, BufferMilliseconds = 24.6, SpeedPartsPerMillion = 12.4, Dropouts = 1 }, null);
		Assert.AreEqual("25", item.Buffer);
		Assert.AreEqual("+12", item.Speed);
		Assert.AreEqual("1", item.Dropouts);
		Assert.AreEqual("", item.Problem);
		// A listener’s browser sets the speed and does not tell it.
		item.ShowStatus(new TargetStatus { Playing = true, BufferMilliseconds = 80 }, null);
		Assert.AreEqual("80", item.Buffer);
		Assert.AreEqual("", item.Speed);
		// While a copy is being opened, there is nothing to show, and nothing wrong.
		item.ShowStatus(new TargetStatus(), null);
		Assert.AreEqual("", item.Buffer);
		Assert.AreEqual("", item.Speed);
		Assert.IsFalse(item.HasProblem);
	}

	[TestMethod]
	public void ShowsWhyTheDeviceIsSilent()
	{
		var item = new DeviceItem("id", "Speakers", DeviceStatus.Enabled, 0);
		var copy = new TargetStatus { Problem = "The device is unplugged.", Dropouts = 2 };
		item.ShowStatus(copy, copy.Problem);
		Assert.AreEqual("", item.Buffer);
		Assert.AreEqual("", item.Speed);
		Assert.AreEqual("2", item.Dropouts);
		Assert.AreEqual("The device is unplugged.", item.Problem);
		Assert.IsTrue(item.HasProblem);
		Assert.AreEqual(MessageBoxImage.Error, item.ProblemImage);
		// Stopped, the row is empty again.
		var changes = new List<string?>();
		item.PropertyChanged += (s, e) => changes.Add(e.PropertyName);
		item.ShowStatus(null, null);
		Assert.AreEqual("", item.Dropouts);
		Assert.AreEqual("", item.Problem);
		Assert.IsFalse(item.HasProblem);
		Assert.AreEqual(MessageBoxImage.None, item.ProblemImage);
		CollectionAssert.Contains(changes, nameof(DeviceItem.HasProblem), "The status drop-down's colour follows HasProblem.");
		CollectionAssert.Contains(changes, nameof(DeviceItem.ProblemImage), "The icon after the name follows ProblemImage.");
	}

	/// <summary>Waiting for Windows, or for the user, is a warning. The source has no copy: what keeps it silent is an error.</summary>
	[TestMethod]
	public void WaitingIsAWarning()
	{
		var item = new DeviceItem("id", "Android (Chrome)", DeviceStatus.Enabled, 0, isListener: true);
		var listener = new TargetStatus { Problem = "Not playing.", IsWaiting = true };
		item.ShowStatus(listener, listener.Problem);
		Assert.AreEqual(MessageBoxImage.Warning, item.ProblemImage);
		var source = new DeviceItem("id", "Speakers", DeviceStatus.Source, 0);
		source.ShowStatus(null, "Windows cannot use it now.");
		Assert.AreEqual(MessageBoxImage.Error, source.ProblemImage);
	}

	[TestMethod]
	public void ShowsTheMicrophones()
	{
		var item = new DeviceItem("id", "Headset Earphone (BT Dongle)", DeviceStatus.Enabled, 0);
		item.ShowMicrophones(new[]
		{
			new RecordingDevice("mic", "Headset Microphone (BT Dongle)", null, false),
			new RecordingDevice("mic 2", "Headset Microphone 2 (BT Dongle)", null, true),
		});
		Assert.IsTrue(item.HasMicrophone);
		Assert.IsTrue(item.MicrophoneOn, "Enabled while any of its microphones is.");
		CollectionAssert.AreEqual(new[] { "mic", "mic 2" }, item.MicrophoneIds.ToArray());
		Assert.AreEqual("Headset Microphone (BT Dongle), Headset Microphone 2 (BT Dongle)", item.MicrophoneNames);
		item.ShowMicrophones(Array.Empty<RecordingDevice>());
		Assert.IsFalse(item.HasMicrophone);
		Assert.IsFalse(item.MicrophoneOn);
	}

	[TestMethod]
	public void ShowsHowLongAfterThePictureItIsHeard()
	{
		var item = new DeviceItem("id", "Headphones (Earbuds)", DeviceStatus.Source, 0);
		item.ShowSync(-170);
		Assert.AreEqual("-170", item.Sync);
		Assert.AreEqual(false, item.InSync, "170 ms before the picture is noticed.");
		item.ShowSync(20);
		Assert.AreEqual("+20", item.Sync);
		Assert.AreEqual(true, item.InSync);
		item.ShowSync(0);
		Assert.AreEqual("0", item.Sync);
		item.ShowSync(null);
		Assert.AreEqual("", item.Sync);
		Assert.IsNull(item.InSync, "Not known, so neither.");
		item.ShowSync(null, needsLag: true);
		Assert.AreEqual("", item.Sync);
		Assert.AreEqual(false, item.InSync, "It plays and was never measured: that is for the user to change.");
	}

	[TestMethod]
	public void KeepsTheDelayWithinWhatTheSlowestNeeds()
	{
		var item = new DeviceItem("id", "Speakers", DeviceStatus.Enabled, 0) { DelayMilliseconds = 5000 };
		Assert.AreEqual(2500, item.DelayMilliseconds, "The longest lag, and a listener’s longest least delay.");
		item.DelayMilliseconds = -5;
		Assert.AreEqual(0, item.DelayMilliseconds);
	}

	[TestMethod]
	public void KeepsTheLagBetweenZeroAndTwoSeconds()
	{
		var item = new DeviceItem("id", "Speakers", DeviceStatus.Enabled, 0) { LagMilliseconds = 5000 };
		Assert.AreEqual(2000, item.LagMilliseconds);
		item.LagMilliseconds = -5;
		Assert.AreEqual(0, item.LagMilliseconds);
		item.LagMilliseconds = null;
		Assert.IsNull(item.LagMilliseconds, "A cleared lag stays cleared: the device is then not lined up.");
	}
}
