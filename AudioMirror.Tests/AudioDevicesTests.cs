using System.Runtime.InteropServices;
using JocysCom.AudioMirror.Audio;
using static JocysCom.AudioMirror.Audio.CoreAudio;

namespace JocysCom.AudioMirror.Tests;

/// <summary>
/// Uses this PC’s real playback devices without playing anything: the copies receive only silence, and the recording test has
/// no devices to copy to.
/// </summary>
[TestClass]
[TestCategory("Device")]
public class AudioDevicesTests
{
	[TestMethod]
	public void ListsThePlaybackDevices()
	{
		var devices = GetDevicesOrSkip();
		Assert.IsTrue(devices.All(d => d.Id.Length > 0 && d.Name.Length > 0), "Every device needs an ID and a name.");
		Assert.IsTrue(devices.Count(d => d.IsDefault) <= 1, "Windows has one default playback device.");
	}

	/// <summary>
	/// Reads each Windows default, for playback, recording and calls. It sets none: setting one, even to the device that already
	/// has it, changes which device Windows chooses when devices come and go.
	/// </summary>
	[TestMethod]
	public void ReadsTheDefaultDevices()
	{
		GetDevicesOrSkip();
		var connected = AudioDevices.GetConnectedIds();
		foreach (DefaultKind kind in Enum.GetValues(typeof(DefaultKind)))
		{
			if (AudioDevices.GetDefaultId(kind) is not { } id)
				continue;
			Console.WriteLine($"{kind}: {AudioDevices.GetName(id)}");
			Assert.IsTrue(connected.Contains(id) && AudioDevices.IsConnected(id), $"The default for {kind} is not connected.");
		}
		Assert.IsFalse(AudioDevices.IsConnected("{0.0.0.00000000}.{00000000-0000-0000-0000-000000000000}"), "No such device.");
	}

	[TestMethod]
	public void ReadsTheVolumeOfEachDevice()
	{
		foreach (var device in GetDevicesOrSkip())
		{
			var (level, muted) = AudioDevices.GetVolume(device.Id);
			Console.WriteLine($"{device.Name}: {level:P0}{(muted ? ", muted" : "")}");
			Assert.IsTrue(level is >= 0 and <= 1, $"{device.Name}: volume {level} is outside 0 to 1.");
		}
	}

	/// <summary>
	/// Gives each device the volume and mute it already has, as the volume slider and speaker button do: only differences are
	/// sent, so nothing reaches the devices and nothing changes.
	/// </summary>
	[TestMethod]
	public void SetsTheVolumeADeviceAlreadyHas()
	{
		foreach (var device in GetDevicesOrSkip())
		{
			var (level, muted) = AudioDevices.GetVolume(device.Id);
			AudioDevices.SetVolume(device.Id, level, muted);
			Assert.AreEqual((level, muted), AudioDevices.GetVolume(device.Id), $"{device.Name}: the volume or mute changed.");
		}
	}

	[TestMethod]
	public void ListsTheRecordingDevices()
	{
		var recordings = AudioDevices.GetRecordingDevices();
		foreach (var recording in recordings)
			Console.WriteLine($"{recording.Name}: {(recording.IsEnabled ? "enabled" : "disabled")}, container {recording.ContainerId}");
		Assert.IsTrue(recordings.All(r => r.Id.Length > 0 && r.Name.Length > 0), "Every recording device needs an ID and a name.");
	}

	/// <summary>
	/// Gives each silent device the effects setting it already has, as its Effects box does: nothing changes, and a device that
	/// is playing is left alone, so no sound is interrupted.
	/// </summary>
	[TestMethod]
	public void SetsTheEffectsADeviceAlreadyHas()
	{
		var silent = GetDevicesOrSkip().Where(d => IsSilent(d.Id)).ToList();
		if (silent.Count == 0)
			Assert.Inconclusive("Every playback device is playing sound.");
		foreach (var device in silent)
		{
			var on = AudioDevices.GetEffects(device.Id);
			AudioDevices.SetEffects(device.Id, on);
			Assert.AreEqual(on, AudioDevices.GetEffects(device.Id), $"{device.Name}: the effects changed.");
		}
	}

	/// <summary>Gives each device’s microphone the state it already has, as its Microphone box does, so nothing changes.</summary>
	[TestMethod]
	public void SetsTheStateAMicrophoneAlreadyHas()
	{
		var recordings = AudioDevices.GetRecordingDevices();
		var microphones = GetDevicesOrSkip().SelectMany(d => AudioDevices.GetOwnMicrophones(d, recordings)).ToList();
		if (microphones.Count == 0)
			Assert.Inconclusive("No playback device has a microphone of its own.");
		foreach (var microphone in microphones)
		{
			AudioDevices.SetEnabled(microphone.Id, microphone.IsEnabled);
			var after = AudioDevices.GetRecordingDevices().Single(r => r.Id == microphone.Id);
			Assert.AreEqual(microphone.IsEnabled, after.IsEnabled, $"{microphone.Name}: its state changed.");
		}
	}

	/// <summary>
	/// Opens a copy on each device in a format the devices do not use, 44.1 kHz, and writes silent packets: nothing is heard,
	/// but the format conversion, the buffer and the speed changes work as they do when copying.
	/// </summary>
	[TestMethod]
	public void OpensASilentCopyOnEachDevice()
	{
		var format = CreateFloatFormat(44100, 2);
		foreach (var device in GetDevicesOrSkip())
		{
			using var stream = new TargetStream(AudioDevices.GetDevice(device.Id), format, 10 * REFTIMES_PER_MILLISEC);
			for (var i = 0; i < 20; i++)
			{
				stream.Write(IntPtr.Zero, 441, silent: true, resumed: i == 0);
				Thread.Sleep(10);
			}
			Assert.IsTrue(stream.BufferMilliseconds > 0, $"{device.Name}: no sound was buffered.");
		}
	}

	/// <summary>Records the default playback device for a moment, with no devices to copy to, so nothing is played.</summary>
	[TestMethod]
	public void RecordsTheDefaultDevice()
	{
		var source = GetDevicesOrSkip().FirstOrDefault(d => d.IsDefault);
		if (source is null)
			Assert.Inconclusive("This PC has no default playback device.");
		using var engine = new MirrorEngine(source.Id, Array.Empty<TargetConfig>());
		engine.Start();
		Thread.Sleep(500);
		Assert.IsNull(engine.SourceProblem, $"Recording {source.Name} failed: {engine.SourceProblem}");
	}

	/// <summary>
	/// Copies from one device to another for a few seconds, the way the app does. Both are devices other than the Windows
	/// default, the source must be quiet, and the test plays only silence on it, so the copy carries nothing to hear.
	/// </summary>
	[TestMethod]
	public void CopiesSilenceFromOneDeviceToAnother()
	{
		var devices = GetDevicesOrSkip().Where(d => !d.IsDefault).ToList();
		if (devices.Count < 2)
			Assert.Inconclusive("The test needs two playback devices besides the Windows default.");
		var source = devices.FirstOrDefault(d => IsSilent(d.Id));
		if (source is null)
			Assert.Inconclusive("No device besides the Windows default is known to be silent, and the test copies only silence.");
		var target = devices.First(d => d != source);
		// Windows sends loopback packets only while something plays on the device: here, silence.
		var player = AudioDevices.Activate<IAudioClient>(AudioDevices.GetDevice(source.Id));
		player.GetMixFormat(out var format);
		try
		{
			Marshal.ThrowExceptionForHR(player.Initialize(AudioClientShareMode.Shared, 0, 200 * REFTIMES_PER_MILLISEC, 0, format, IntPtr.Zero));
			var render = AudioDevices.GetService<IAudioRenderClient>(player);
			player.GetBufferSize(out var bufferFrames);
			using var engine = new MirrorEngine(source.Id, new[] { new TargetConfig(target.Id, 0) });
			player.Start();
			engine.Start();
			var clock = System.Diagnostics.Stopwatch.StartNew();
			while (clock.Elapsed < TimeSpan.FromSeconds(4))
			{
				player.GetCurrentPadding(out var padding);
				var frames = bufferFrames - padding;
				if (frames > 0)
				{
					render.GetBuffer(frames, out _);
					render.ReleaseBuffer(frames, AUDCLNT_BUFFERFLAGS_SILENT);
				}
				Thread.Sleep(50);
			}
			Assert.IsNull(engine.SourceProblem, $"Recording {source.Name} failed: {engine.SourceProblem}");
			var status = engine.GetStatus().Single();
			Assert.IsNull(status.Problem, $"Copying to {target.Name} failed: {status.Problem}");
			Console.WriteLine($"{source.Name} to {target.Name}: buffer {status.BufferMilliseconds:0.0} ms, "
				+ $"speed {status.SpeedPartsPerMillion:+0;-0;0} ppm, dropouts {status.Dropouts}");
			Assert.IsTrue(status.BufferMilliseconds is > 10 and < 50,
				$"{target.Name} buffered {status.BufferMilliseconds:0.0} ms, expected about 24 ms.");
			Assert.AreEqual(0L, status.Dropouts, "The copy ran out of sound.");
			player.Stop();
		}
		finally
		{
			Marshal.FreeCoTaskMem(format);
			AudioDevices.Release(player);
		}
	}

	/// <summary>
	/// True when nothing plays on the device: its level reads 0 while it is unmuted and its volume is above 0. A muted device,
	/// or one at 0%, may read 0 even while a program plays on it, so it never counts as silent.
	/// </summary>
	private static bool IsSilent(string deviceId)
	{
		var (level, muted) = AudioDevices.GetVolume(deviceId);
		return !muted && level > 0 && GetPeak(deviceId) == 0;
	}

	/// <summary>The loudest sample the device is playing now, from 0 for silence to 1.</summary>
	private static float GetPeak(string deviceId)
	{
		var iid = new Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064");
		AudioDevices.GetDevice(deviceId).Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var instance);
		((IAudioMeterInformation)instance).GetPeakValue(out var peak);
		return peak;
	}

	[ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IAudioMeterInformation
	{
		void GetPeakValue(out float peak);
	}

	private static List<PlaybackDevice> GetDevicesOrSkip()
	{
		var devices = AudioDevices.GetPlaybackDevices();
		if (devices.Count == 0)
			Assert.Inconclusive("This PC has no playback device.");
		return devices;
	}

	/// <summary>A 32-bit float WAVEFORMATEXTENSIBLE.</summary>
	private static WaveFormatExtensible CreateFloatFormat(int sampleRate, int channels)
		=> new()
		{
			FormatTag = WAVE_FORMAT_EXTENSIBLE,
			Channels = (ushort)channels,
			SamplesPerSec = (uint)sampleRate,
			BitsPerSample = 32,
			ValidBitsPerSample = 32,
			BlockAlign = (ushort)(channels * 4),
			AvgBytesPerSec = (uint)(sampleRate * channels * 4),
			ExtraSize = 22,
			ChannelMask = channels == 2 ? 3u : 0u,
			SubFormat = KSDATAFORMAT_SUBTYPE_IEEE_FLOAT,
		};
}
