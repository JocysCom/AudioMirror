using System.Runtime.InteropServices;
using JocysCom.AudioMirror.Audio;
using static JocysCom.AudioMirror.Audio.CoreAudio;

namespace JocysCom.AudioMirror.Tests;

/// <summary>
/// What Audio Mirror makes of the devices, names and errors that Windows gives, with ones made up for the test: no device of this
/// PC is used.
/// </summary>
[TestClass]
public class DeviceRulesTests
{
	private static readonly Guid Headset = new("00000000-0000-0000-0000-000000000001");
	private static readonly Guid OtherHeadset = new("00000000-0000-0000-0000-000000000002");

	private static readonly List<RecordingDevice> Recordings = new()
	{
		new("mic", "Headset Microphone (BT Dongle)", Headset, false),
		new("other mic", "Microphone (USB Transmitter)", OtherHeadset, true),
		new("array", "Microphone Array (built in)", ComputerContainerId, true),
		new("stereo mix", "Stereo Mix (Realtek(R) Audio)", ComputerContainerId, false),
		new("no container", "Line In", null, true),
	};

	[TestMethod]
	public void FindsTheHeadsetsOwnMicrophone()
	{
		var headset = new PlaybackDevice("earphones", "Headset Earphone (BT Dongle)", false, Headset);
		var microphones = AudioDevices.GetOwnMicrophones(headset, Recordings);
		CollectionAssert.AreEqual(new[] { "mic" }, microphones.Select(m => m.Id).ToArray());
	}

	/// <summary>The built-in speakers share their container with the computer’s microphones and Stereo Mix, none of them theirs.</summary>
	[TestMethod]
	public void GivesBuiltInDevicesNoMicrophone()
	{
		var speakers = new PlaybackDevice("speakers", "Speakers (Realtek(R) Audio)", true, ComputerContainerId);
		Assert.AreEqual(0, AudioDevices.GetOwnMicrophones(speakers, Recordings).Count);
	}

	[TestMethod]
	public void GivesADeviceWithoutAContainerNoMicrophone()
	{
		var device = new PlaybackDevice("device", "Speakers", false, null);
		Assert.AreEqual(0, AudioDevices.GetOwnMicrophones(device, Recordings).Count);
	}

	/// <summary>The AK5371 microphone chip reports its name padded to 25 characters, and Windows keeps the spaces.</summary>
	[TestMethod]
	public void RemovesTheSpacesADevicePadsItsNameWith()
		=> Assert.AreEqual("Microphone (AK5371)", AudioDevices.TidyName("Microphone (AK5371                   )"));

	[TestMethod]
	public void ShowsADisabledMicrophoneAsDisabled()
	{
		Assert.AreEqual("Microphone (AK5371) • Disabled", new RecordingDevice("id", "Microphone (AK5371)", null, false).ToString());
		Assert.AreEqual("Microphone (AK5371)", new RecordingDevice("id", "Microphone (AK5371)", null, true).ToString());
	}

	[TestMethod]
	public void KeepsOtherNamesAsTheyAre()
	{
		foreach (var name in new[] { "Headphones (Bluetooth Earbuds 2)", "Microphone Array (Intel® Smart Sound Technology for Digital Microphones)" })
			Assert.AreEqual(name, AudioDevices.TidyName(name));
	}

	/// <summary>
	/// A device unplugged just as it is used gives any of these, by its driver: each has to be taken as the device’s, as another
	/// exception would end Audio Mirror.
	/// </summary>
	[TestMethod]
	[DataRow(0x88890004, DisplayName = "AUDCLNT_E_DEVICE_INVALIDATED")]
	[DataRow(0x80070490, DisplayName = "Element not found")]
	[DataRow(0x80070002, DisplayName = "File not found")]
	[DataRow(0x80070003, DisplayName = "Path not found")]
	[DataRow(0x80070005, DisplayName = "Access denied")]
	[DataRow(0x80070057, DisplayName = "Invalid argument")]
	[DataRow(0x80004001, DisplayName = "Not implemented")]
	[DataRow(0x80004002, DisplayName = "No such interface")]
	public void TakesEachErrorOfADeviceAsTheDevices(uint code)
	{
		var error = Marshal.GetExceptionForHR(unchecked((int)code), new IntPtr(-1))!;
		Assert.IsTrue(AudioDevices.IsDeviceError(error), error.GetType().Name);
	}
}
