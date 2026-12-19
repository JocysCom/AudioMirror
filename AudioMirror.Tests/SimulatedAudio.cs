using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using static JocysCom.AudioMirror.Audio.CoreAudio;

namespace JocysCom.AudioMirror.Tests;

/// <summary>
/// Playback devices without a sound card, for the audio thread to record and play on as it does on Windows’. Time moves only with
/// <see cref="Pass"/>, by one 10 ms period: every device then plays a period of what waits in its streams and keeps it in
/// <see cref="SimulatedDevice.Played"/>, so that a test can check each frame. One clock drives all of them, so nothing drifts.
/// </summary>
internal sealed class SimulatedAudio : IDisposable
{
	public const int SampleRate = 48000;
	public const int Channels = 2;

	/// <summary>A period’s frames.</summary>
	public const int Period = 480;

	/// <summary>The music’s samples repeat after this many frames, over a second: each tells its place in the music.</summary>
	private const int MusicLength = 65521;

	private readonly object _lock = new();
	private readonly Dictionary<string, SimulatedDevice> _devices = new();

	public SimulatedAudio(params string[] ids)
	{
		foreach (var id in ids)
			_devices[id] = new SimulatedDevice(_lock);
		Source = _devices[ids[0]];
	}

	/// <summary>The first device, whose sound is recorded.</summary>
	public SimulatedDevice Source { get; }

	public SimulatedDevice this[string id] => _devices[id];

	/// <summary>Where a frame of the music starts: one added to the last, so that silence, 0, is none of them.</summary>
	public static float Music(long frame) => (frame % MusicLength + 1) / 65536f;

	/// <summary>A device as Windows would give it; an error while it is unplugged.</summary>
	public IMMDevice GetDevice(string id)
	{
		var device = _devices[id];
		device.Check();
		return device;
	}

	/// <summary>Moves the time on by periods of 10 ms, each once the audio thread has copied the one before.</summary>
	public void Pass(int count = 1)
	{
		for (var i = 0; i < count; i++)
			HoldUp(1);
	}

	/// <summary>Moves the time on by this many periods while the audio thread is held up: it then finds all of them waiting.</summary>
	public void HoldUp(int periods)
	{
		// The pulses’ thread fills its stream by the real clock, which this one may outrun.
		WaitUntil(() => Source.HasPeriod, "the source’s streams to have sound");
		lock (_lock)
		{
			for (var i = 0; i < periods; i++)
			{
				foreach (var device in _devices.Values)
					device.PlayPeriod();
			}
		}
		Source.SignalRecordings();
		WaitUntil(() => Source.AreRecordingsRead, "the recording to be read");
	}

	/// <summary>Moves the time on, about as fast as it goes, until something has happened on the audio thread or in the background.</summary>
	public void PassUntil(Func<bool> condition, string what)
		=> WaitUntil(() =>
		{
			Pass();
			Thread.Sleep(1);
			return condition();
		}, what);

	private static void WaitUntil(Func<bool> condition, string what)
	{
		var end = DateTime.UtcNow.AddSeconds(10);
		while (!condition())
		{
			if (DateTime.UtcNow > end)
				throw new TimeoutException($"Waited too long for {what}.");
			Thread.Sleep(0);
		}
	}

	/// <summary>
	/// How many frames after the source a device played the music, over part of its record. Fails unless it played every frame of it
	/// there, in order, with no gap.
	/// </summary>
	/// <param name="volume">How loud the copy is, beside the music itself.</param>
	public long MusicDelay(string id, int from, int to, double volume = 1)
	{
		var played = _devices[id].Played;
		var first = PlaceAt(from);
		for (var i = from + 1; i < to; i++)
			Assert.AreEqual((first + i - from) % MusicLength, PlaceAt(i), $"{id}: frame {i}, {(i - from) / 48.0:0.00} ms on, does not follow on.");
		return ((from - Source.MusicStart - first) % MusicLength + MusicLength) % MusicLength;

		long PlaceAt(int index)
		{
			Assert.AreNotEqual(0f, played[index], $"{id}: frame {index} is silent.");
			return (long)Math.Round(played[index] / volume * 65536) - 1;
		}
	}

	public void Dispose()
	{
		foreach (var device in _devices.Values)
			device.Dispose();
	}
}

/// <summary>A simulated device: its streams, its volume and what it played.</summary>
internal sealed class SimulatedDevice : IMMDevice, IAudioEndpointVolume, IDisposable
{
	private readonly object _lock;
	private readonly List<SimulatedStream> _streams = new();

	public SimulatedDevice(object sharedLock)
	{
		_lock = sharedLock;
	}

	/// <summary>Every frame played, the first channel of it, since the simulation began.</summary>
	public List<float> Played { get; } = new();

	/// <summary>A player plays music here from now on, until it is false again.</summary>
	public bool PlaysMusic
	{
		set
		{
			lock (_lock)
				MusicStart = value ? Played.Count : -1;
		}
	}

	/// <summary>The place in <see cref="Played"/> where the music started; below 0 without any.</summary>
	public int MusicStart { get; private set; } = -1;

	/// <summary>Whether the device has no volume control of its own, so that Windows changes the sound before it is recorded.</summary>
	public bool SoftwareVolume { get; set; }

	public float Decibels { get; set; }

	/// <summary>Set to make the device take its time to open, until it is signalled.</summary>
	public ManualResetEventSlim? Opening { get; set; }

	/// <summary>The code with which every call to the device or its streams fails; 0 while they work.</summary>
	public int Error { get; set; }

	/// <summary>How many calls failed with it.</summary>
	public int Refusals { get; private set; }

	/// <summary>Every call to the device or its streams fails, as when its cable is pulled.</summary>
	public bool Unplugged
	{
		set => Error = value ? AUDCLNT_E_DEVICE_INVALIDATED : 0;
	}

	/// <summary>Whether every frame written to the device had the music’s two channels: the second is the first turned over.</summary>
	public bool IsStereo { get; set; } = true;

	/// <summary>How many streams were opened to play on the device.</summary>
	public int Opened { get; private set; }

	/// <summary>Whether the audio thread records the device.</summary>
	public bool IsRecorded
	{
		get { lock (_lock) return Recordings.Any(); }
	}

	/// <summary>Whether each stream that plays has a period of sound waiting.</summary>
	public bool HasPeriod
	{
		get { lock (_lock) return Playing.All(s => s.Queued >= SimulatedAudio.Period); }
	}

	/// <summary>Whether the audio thread has taken every packet recorded and waits for the next.</summary>
	public bool AreRecordingsRead
	{
		get { lock (_lock) return Recordings.All(s => s.IsRead); }
	}

	private IEnumerable<SimulatedStream> Playing => _streams.Where(s => s.IsRunning && !s.IsRecording);

	private IEnumerable<SimulatedStream> Recordings => _streams.Where(s => s.IsRunning && s.IsRecording);

	/// <summary>Plays a period of every stream, and gives it to the recordings when anything played, as Windows does.</summary>
	public void PlayPeriod()
	{
		var sound = new float[SimulatedAudio.Period];
		foreach (var stream in Playing)
			stream.Play(sound);
		var active = MusicStart >= 0 || Playing.Any();
		for (var i = 0; MusicStart >= 0 && i < sound.Length; i++)
			sound[i] += SimulatedAudio.Music(Played.Count + i - MusicStart);
		Played.AddRange(sound);
		if (!active)
			return;
		var volume = SoftwareVolume ? (float)Math.Pow(10, Decibels / 20) : 1;
		foreach (var stream in Recordings)
			stream.Record(sound.Select(s => s * volume).ToArray());
	}

	public void SignalRecordings()
	{
		lock (_lock)
		{
			foreach (var stream in Recordings)
				stream.Signal();
		}
	}

	/// <summary>Fails while the device has an error, as Windows’ calls do: the text is a leftover, only the code tells what is wrong.</summary>
	public void Check()
	{
		if (Error == 0)
			return;
		Refusals++;
		throw new COMException("Not implemented", Error);
	}

	public void Activate(ref Guid iid, uint clsCtx, IntPtr activationParams, out object instance)
	{
		if (iid == typeof(IAudioEndpointVolume).GUID)
		{
			instance = this;
			return;
		}
		Opening?.Wait();
		Check();
		var stream = new SimulatedStream(this, _lock);
		lock (_lock)
		{
			_streams.Add(stream);
			Opened++;
		}
		instance = stream;
	}

	public void GetMasterVolumeLevel(out float levelDecibels) => levelDecibels = Decibels;

	public void QueryHardwareSupport(out uint hardwareSupport) => hardwareSupport = SoftwareVolume ? 0 : ENDPOINT_HARDWARE_SUPPORT_VOLUME;

	public void Dispose()
	{
		lock (_lock)
		{
			foreach (var stream in _streams)
				stream.Dispose();
		}
	}

	#region Not called

	public void OpenPropertyStore(uint access, out IPropertyStore properties) => throw new NotImplementedException();
	public void GetId(out string id) => throw new NotImplementedException();
	public void GetState(out uint state) => throw new NotImplementedException();
	public void RegisterControlChangeNotify(IntPtr notify) => throw new NotImplementedException();
	public void UnregisterControlChangeNotify(IntPtr notify) => throw new NotImplementedException();
	public void GetChannelCount(out uint channelCount) => throw new NotImplementedException();
	public void SetMasterVolumeLevel(float levelDecibels, ref Guid eventContext) => throw new NotImplementedException();
	public void SetMasterVolumeLevelScalar(float level, ref Guid eventContext) => throw new NotImplementedException();
	public void GetMasterVolumeLevelScalar(out float level) => throw new NotImplementedException();
	public void SetChannelVolumeLevel(uint channel, float levelDecibels, ref Guid eventContext) => throw new NotImplementedException();
	public void SetChannelVolumeLevelScalar(uint channel, float level, ref Guid eventContext) => throw new NotImplementedException();
	public void GetChannelVolumeLevel(uint channel, out float levelDecibels) => throw new NotImplementedException();
	public void GetChannelVolumeLevelScalar(uint channel, out float level) => throw new NotImplementedException();
	public void SetMute(bool mute, ref Guid eventContext) => throw new NotImplementedException();
	public void GetMute(out bool mute) => throw new NotImplementedException();
	public void GetVolumeStepInfo() => throw new NotImplementedException();
	public void VolumeStepUp() => throw new NotImplementedException();
	public void VolumeStepDown() => throw new NotImplementedException();

	#endregion
}

/// <summary>A stream of a simulated device, and its services: it plays what is written to it, or records what the device plays.</summary>
internal sealed class SimulatedStream : IAudioClient, IAudioRenderClient, IAudioCaptureClient, IAudioClock, IAudioClockAdjustment, IDisposable
{
	private const int BlockAlign = SimulatedAudio.Channels * sizeof(float);

	private readonly SimulatedDevice _device;
	private readonly object _lock;

	/// <summary>The first channel’s frames waiting to play.</summary>
	private readonly Queue<float> _queue = new();

	/// <summary>The packets waiting to be read.</summary>
	private readonly Queue<float[]> _packets = new();

	private IntPtr _buffer;
	private int _bufferFrames;
	private EventWaitHandle? _ready;
	private Thread? _reader;
	private bool _read = true;
	private long _played;
	private ulong _recorded;

	public SimulatedStream(SimulatedDevice device, object sharedLock)
	{
		_device = device;
		_lock = sharedLock;
	}

	public bool IsRunning { get; private set; }

	public bool IsRecording { get; private set; }

	public int Queued => _queue.Count;

	/// <summary>Every packet was read, and the thread that read them is done with them: it waits for the next.</summary>
	public bool IsRead => _read && (_reader is null || (_reader.ThreadState & ThreadState.WaitSleepJoin) != 0);

	/// <summary>Adds the stream’s next period to what the device plays; the rest is silent where the stream has run dry.</summary>
	public void Play(float[] sound)
	{
		for (var i = 0; i < sound.Length && _queue.Count > 0; i++)
			sound[i] += _queue.Dequeue();
		_played += sound.Length;
	}

	public void Record(float[] sound)
	{
		_packets.Enqueue(sound);
		_read = false;
	}

	public void Signal() => _ready?.Set();

	public int Initialize(AudioClientShareMode shareMode, uint streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid)
	{
		_device.Check();
		IsRecording = (streamFlags & AUDCLNT_STREAMFLAGS_LOOPBACK) != 0;
		_bufferFrames = (int)(bufferDuration * SimulatedAudio.SampleRate / REFTIMES_PER_SEC);
		_buffer = Marshal.AllocHGlobal(_bufferFrames * BlockAlign);
		return 0;
	}

	public void GetBufferSize(out uint bufferFrames) => bufferFrames = (uint)_bufferFrames;

	public void GetCurrentPadding(out uint paddingFrames)
	{
		_device.Check();
		lock (_lock)
			paddingFrames = (uint)_queue.Count;
	}

	public void GetMixFormat(out IntPtr deviceFormat)
	{
		deviceFormat = Marshal.AllocCoTaskMem(Marshal.SizeOf<WaveFormatExtensible>());
		Marshal.StructureToPtr(new WaveFormatExtensible
		{
			FormatTag = WAVE_FORMAT_EXTENSIBLE,
			Channels = SimulatedAudio.Channels,
			SamplesPerSec = SimulatedAudio.SampleRate,
			AvgBytesPerSec = SimulatedAudio.SampleRate * BlockAlign,
			BlockAlign = BlockAlign,
			BitsPerSample = 32,
			ExtraSize = 22,
			ValidBitsPerSample = 32,
			ChannelMask = 3,
			SubFormat = KSDATAFORMAT_SUBTYPE_IEEE_FLOAT,
		}, deviceFormat, false);
	}

	public void GetDevicePeriod(out long defaultPeriod, out long minimumPeriod) => defaultPeriod = minimumPeriod = 10 * REFTIMES_PER_MILLISEC;

	public void Start()
	{
		_device.Check();
		lock (_lock)
			IsRunning = true;
	}

	public void Stop()
	{
		lock (_lock)
			IsRunning = false;
	}

	public void SetEventHandle(IntPtr eventHandle)
		=> _ready = new EventWaitHandle(false, EventResetMode.AutoReset) { SafeWaitHandle = new SafeWaitHandle(eventHandle, false) };

	public void GetService(ref Guid iid, out object service) => service = this;

	public void GetBuffer(uint framesRequested, out IntPtr data)
	{
		_device.Check();
		lock (_lock)
			Assert.IsTrue(framesRequested + _queue.Count <= _bufferFrames, "More was written than the stream’s buffer holds.");
		data = _buffer;
	}

	public void ReleaseBuffer(uint framesWritten, uint flags)
	{
		_device.Check();
		var samples = new float[framesWritten * SimulatedAudio.Channels];
		if ((flags & AUDCLNT_BUFFERFLAGS_SILENT) == 0)
			Marshal.Copy(_buffer, samples, 0, samples.Length);
		lock (_lock)
		{
			for (var i = 0; i < samples.Length; i += SimulatedAudio.Channels)
			{
				_queue.Enqueue(samples[i]);
				_device.IsStereo &= samples[i + 1] == -samples[i];
			}
		}
	}

	public int GetBuffer(out IntPtr data, out uint framesToRead, out uint flags, out ulong devicePosition, out ulong qpcPosition)
	{
		_device.Check();
		lock (_lock)
		{
			var packet = _packets.Dequeue();
			// The second channel is the first turned over: see IsStereo.
			var samples = packet.SelectMany(s => new[] { s, -s }).ToArray();
			Marshal.Copy(samples, 0, _buffer, samples.Length);
			data = _buffer;
			framesToRead = (uint)packet.Length;
			flags = 0;
			devicePosition = _recorded;
			_recorded += framesToRead;
		}
		// The engine does not use it.
		qpcPosition = 0;
		return 0;
	}

	public void ReleaseBuffer(uint framesRead)
	{
	}

	public void GetNextPacketSize(out uint framesInNextPacket)
	{
		_device.Check();
		lock (_lock)
		{
			_reader = Thread.CurrentThread;
			_read = _packets.Count == 0;
			framesInNextPacket = _read ? 0 : (uint)_packets.Peek().Length;
		}
	}

	public void GetFrequency(out ulong frequency) => frequency = SimulatedAudio.SampleRate;

	/// <summary>The frames played, and when the next one plays: by the simulation’s own time, which starts at 1 s.</summary>
	public void GetPosition(out ulong position, out ulong qpcPosition)
	{
		_device.Check();
		lock (_lock)
		{
			position = (ulong)_played;
			qpcPosition = (ulong)TimeAt(_device.Played.Count);
		}
	}

	/// <summary>When a device plays a place of <see cref="SimulatedDevice.Played"/>, in Core Audio’s units: from one second on.</summary>
	public static long TimeAt(long frame) => REFTIMES_PER_SEC + frame * REFTIMES_PER_SEC / SimulatedAudio.SampleRate;

	/// <summary>The place that a device plays at a time: the other way round.</summary>
	public static long FrameAt(long time) => (long)Math.Round((time - REFTIMES_PER_SEC) * (double)SimulatedAudio.SampleRate / REFTIMES_PER_SEC);

	public void SetSampleRate(float sampleRate)
	{
		// Every device keeps the same time, so that the copies’ small speed changes have nothing to follow.
	}

	public void Dispose()
	{
		IsRunning = false;
		Marshal.FreeHGlobal(_buffer);
		_buffer = IntPtr.Zero;
	}

	#region Not called

	public void GetStreamLatency(out long latency) => throw new NotImplementedException();
	public int IsFormatSupported(AudioClientShareMode shareMode, IntPtr format, out IntPtr closestMatch) => throw new NotImplementedException();
	public void Reset() => throw new NotImplementedException();

	#endregion
}
