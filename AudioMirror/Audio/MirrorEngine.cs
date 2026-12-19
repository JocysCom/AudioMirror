using System.Diagnostics;
using System.Runtime.InteropServices;
using static JocysCom.AudioMirror.Audio.CoreAudio;

namespace JocysCom.AudioMirror.Audio;

/// <summary>A device to copy to, and its extra delay.</summary>
internal sealed class TargetConfig
{
	public TargetConfig(string deviceId, int delayMilliseconds)
	{
		DeviceId = deviceId;
		DelayMilliseconds = delayMilliseconds;
	}

	public string DeviceId { get; }

	public int DelayMilliseconds { get; }
}

/// <summary>What one copy or listener is doing, for the window to show.</summary>
internal sealed class TargetStatus
{
	public string DeviceId { get; set; } = "";

	public bool Playing { get; set; }

	/// <summary>Why it does not play; null while it does, and while a copy is being opened.</summary>
	public string? Problem { get; set; }

	/// <summary>The problem is no fault: it waits for Windows, or for the user.</summary>
	public bool IsWaiting { get; set; }

	public double BufferMilliseconds { get; set; }

	/// <summary>How much faster (+) or slower (-) than normal a copy plays, per million; null for a listener, whose browser sets it.</summary>
	public double? SpeedPartsPerMillion { get; set; }

	public long Dropouts { get; set; }

	/// <summary>The delay a listener’s network needs, in milliseconds; 0 while the delay it has is enough, and for a device.</summary>
	public int LeastDelayMilliseconds { get; set; }
}

/// <summary>
/// Copies what one playback device plays to other playback devices, and to browsers listening over the local network. One
/// audio thread records the source with Windows loopback capture and writes each packet to every copy as soon as it arrives,
/// so the copies add only the buffer they need.
/// The window adds and removes copies and changes their delays while it runs: each change is heard on that copy alone, and the
/// others play on. A device that fails, or is unplugged, is opened again every few seconds.
/// </summary>
internal sealed class MirrorEngine : IDisposable
{
	/// <summary>How long the source may buffer while the audio thread is busy.</summary>
	private const long CaptureBufferTime = 100 * REFTIMES_PER_MILLISEC;

	/// <summary>
	/// A gap this long between packets is a pause in playback, or a stall of this thread that lost sound, as the source’s buffer
	/// holds no more: the copies start again aligned, and the empty buffers are not counted as dropouts.
	/// </summary>
	private static readonly TimeSpan ResumeGap = TimeSpan.FromMilliseconds(100);

	/// <summary>
	/// A gap this long is a pause too when the packet after it does not follow on from the one before: Windows stops a device
	/// about 400 ms after its last player, and one starting again just then leaves a short pause. After a stall of this thread
	/// the sound follows on: it waited in the source’s buffer.
	/// </summary>
	private static readonly TimeSpan ShortPause = TimeSpan.FromMilliseconds(30);

	private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

	/// <summary>How long Windows may take to open a device before its row says that it is waiting.</summary>
	private static readonly TimeSpan OpeningTime = TimeSpan.FromSeconds(3);

	/// <summary>
	/// How long <see cref="Dispose"/> waits for the audio thread, as <see cref="PulsePlayer"/> does for its own: a faulty driver
	/// can hang a device call, and the window must not hang with it.
	/// </summary>
	internal static readonly TimeSpan StopWait = TimeSpan.FromSeconds(2);

	private static readonly TimeSpan StatusInterval = TimeSpan.FromMilliseconds(200);

	private readonly Func<string, IMMDevice> _getDevice;
	private readonly ManualResetEvent _stop = new(false);
	private readonly AutoResetEvent _packetReady = new(false);
	private Thread? _thread;
	private volatile string? _sourceProblem;
	private volatile TargetStatus[] _status = Array.Empty<TargetStatus>();

	/// <summary>The devices to copy to, as the window last set them: replaced whole, so that the audio thread sees each change.</summary>
	private volatile TargetConfig[] _targets = Array.Empty<TargetConfig>();

	/// <summary>Browsers listening over the local network, which get every packet too; null while none may.</summary>
	private volatile Network.ListenerHub? _listeners;

	/// <summary>The pulses last played, to measure a lag.</summary>
	private volatile PulsePlayer? _pulses;

	/// <param name="targets">The devices to copy to, and the listeners: see <see cref="Set"/>.</param>
	/// <param name="getDevice">Gets a device by its ID: Windows’, unless a test gives its own.</param>
	public MirrorEngine(string sourceId, IEnumerable<TargetConfig> targets, Network.ListenerHub? listeners = null,
		Func<string, IMMDevice>? getDevice = null)
	{
		SourceId = sourceId;
		_getDevice = getDevice ?? AudioDevices.GetDevice;
		Set(targets, listeners);
	}

	/// <summary>The device whose sound is copied: another one needs another engine.</summary>
	public string SourceId { get; }

	/// <summary>Null while the source is recorded; otherwise why it is not.</summary>
	public string? SourceProblem => _sourceProblem;

	public TargetStatus[] GetStatus() => _status;

	/// <summary>
	/// Copies to these devices from now on, each with its delay, and to the listeners of this hub, null for none. Only what differs
	/// from before changes: a device added or removed, or a new delay, leaves every other copy playing on.
	/// </summary>
	public void Set(IEnumerable<TargetConfig> targets, Network.ListenerHub? listeners)
	{
		_targets = targets.ToArray();
		_listeners = listeners;
	}

	/// <summary>
	/// Plays pulses on one device or listener alone, to measure its lag, until the player returned is disposed. A copy or listener
	/// gets them in place of the source’s sound, while the others play that on. On the source they are part of its sound, so every
	/// copy and listener gets silence instead for as long.
	/// </summary>
	/// <param name="id">The source, a copy’s device, or a listener.</param>
	/// <param name="laterMilliseconds">How long after the source it is due to play a sound.</param>
	public PulsePlayer PlayPulses(string id, Pulse pulse, int laterMilliseconds)
		=> _pulses = new PulsePlayer(() => _getDevice(SourceId), pulse, laterMilliseconds, id == SourceId ? null : id);

	public void Start()
	{
		_thread = new Thread(Run) { IsBackground = true, Name = "Audio Mirror", Priority = ThreadPriority.Highest };
		// It joins the multithreaded COM apartment, as the threads that open the copies do, so each can use the others’ objects.
		_thread.SetApartmentState(ApartmentState.MTA);
		_thread.Start();
	}

	public void Dispose()
	{
		_stop.Set();
		// A thread still stuck in a device call uses the events when it returns, and then ends: Windows frees them when the program
		// ends.
		if (_thread?.Join(StopWait) == false)
			return;
		_stop.Dispose();
		_packetReady.Dispose();
	}

	private void Run()
	{
		uint taskIndex = 0;
		var mmcss = AvSetMmThreadCharacteristics("Pro Audio", ref taskIndex);
		try
		{
			while (!_stop.WaitOne(0))
			{
				try
				{
					MirrorSource();
				}
				catch (Exception ex)
				{
					// Usually the source device is gone or refused the stream. Any other error is reported the same way, as an
					// error escaping this thread would end the program: say why, and try again shortly.
					_sourceProblem = AudioDevices.Explain(ex);
					_stop.WaitOne(RetryDelay);
				}
			}
		}
		finally
		{
			if (mmcss != IntPtr.Zero)
				AvRevertMmThreadCharacteristics(mmcss);
		}
	}

	private void MirrorSource()
	{
		var capture = AudioDevices.Activate<IAudioClient>(_getDevice(SourceId));
		IAudioCaptureClient? captureClient = null;
		capture.GetMixFormat(out var formatPointer);
		var slots = new List<Slot>();
		try
		{
			var format = Marshal.PtrToStructure<WaveFormatExtensible>(formatPointer);
			capture.GetDevicePeriod(out var sourcePeriod, out _);
			var flags = AUDCLNT_STREAMFLAGS_LOOPBACK | AUDCLNT_STREAMFLAGS_EVENTCALLBACK;
			Marshal.ThrowExceptionForHR(capture.Initialize(AudioClientShareMode.Shared, flags, CaptureBufferTime, 0, formatPointer, IntPtr.Zero));
			capture.SetEventHandle(_packetReady.SafeWaitHandle.DangerousGetHandle());
			captureClient = AudioDevices.GetService<IAudioCaptureClient>(capture);
			capture.Start();
			_sourceProblem = null;
			TargetConfig[]? targets = null;
			Network.ListenerHub? listeners = null;
			var pulseSound = new PulseSound(format.Channels);
			var sincePacket = Stopwatch.StartNew();
			var nextPlace = 0UL;
			var sinceStatus = Stopwatch.StartNew();
			var waitHandles = new WaitHandle[] { _stop, _packetReady };
			// With nothing playing, Windows sends no packets: the timeout keeps following the window’s changes, reopening failed
			// copies and updating the status.
			while (WaitHandle.WaitAny(waitHandles, 20) != 0)
			{
				if (targets != _targets)
				{
					targets = _targets;
					ChangeSlots(slots, targets);
				}
				foreach (var slot in slots)
					slot.OpenIfDue(_getDevice, format, sourcePeriod);
				if (listeners != _listeners)
				{
					listeners = _listeners;
					listeners?.SetFormat(format);
				}
				var pulses = _pulses is { IsPlaying: true } playing ? playing : null;
				while (ReadPacket(captureClient, slots, listeners, pulses, pulseSound, sincePacket, ref nextPlace))
					sincePacket.Restart();
				if (pulses is { CopyId: not null })
					pulseSound.TakeReading(pulses, nextPlace);
				if (sinceStatus.Elapsed >= StatusInterval)
				{
					PublishStatus(slots);
					sinceStatus.Restart();
				}
			}
			capture.Stop();
		}
		finally
		{
			foreach (var slot in slots)
				slot.Close();
			PublishStatus(slots);
			AudioDevices.Release(captureClient);
			AudioDevices.Release(capture);
			Marshal.FreeCoTaskMem(formatPointer);
		}
	}

	/// <summary>Adds a copy for each device without one, closes the copies of devices no longer wanted, and gives each its delay.</summary>
	private static void ChangeSlots(List<Slot> slots, TargetConfig[] targets)
	{
		foreach (var slot in slots.Where(s => targets.All(t => t.DeviceId != s.DeviceId)).ToList())
		{
			slot.Close();
			slots.Remove(slot);
		}
		foreach (var target in targets)
		{
			var slot = slots.FirstOrDefault(s => s.DeviceId == target.DeviceId);
			if (slot is null)
				slots.Add(slot = new Slot(target.DeviceId));
			slot.SetDelay(target.DelayMilliseconds);
		}
	}

	/// <summary>Whether the time since the packet before was a pause in playback: the copies then start again aligned.</summary>
	/// <param name="followsOn">True when the packet starts where the one before ended, by Windows’ count of the source’s frames.</param>
	internal static bool IsPause(TimeSpan gap, bool followsOn) => gap >= (followsOn ? ResumeGap : ShortPause);

	/// <summary>Copies one packet to every open copy and every listener. Returns false when no packet is waiting.</summary>
	/// <param name="pulses">Pulses that play now: see <see cref="PlayPulses"/>.</param>
	/// <param name="nextPlace">Where the packet starts if it follows on from the one before; moved to its end.</param>
	private static unsafe bool ReadPacket(IAudioCaptureClient captureClient, List<Slot> slots, Network.ListenerHub? listeners,
		PulsePlayer? pulses, PulseSound pulseSound, Stopwatch sincePacket, ref ulong nextPlace)
	{
		captureClient.GetNextPacketSize(out var next);
		if (next == 0)
			return false;
		var hr = captureClient.GetBuffer(out var data, out var frames, out var flags, out var place, out _);
		if (hr == AUDCLNT_S_BUFFER_EMPTY)
			return false;
		Marshal.ThrowExceptionForHR(hr);
		var silent = (flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0;
		var resumed = IsPause(sincePacket.Elapsed, followsOn: place == nextPlace);
		nextPlace = place + frames;
		// The source’s own pulses are in its sound: no copy or listener is to play them too.
		silent |= pulses is { CopyId: null };
		var pulsesId = pulses?.CopyId;
		fixed (float* samples = pulsesId is null ? null : pulseSound.Read(pulses!, place, (int)frames))
		{
			var pulseData = (IntPtr)samples;
			foreach (var slot in slots)
			{
				if (slot.DeviceId == pulsesId)
					slot.Write(pulseData, (int)frames, silent: pulseData == IntPtr.Zero, resumed);
				else
					slot.Write(data, (int)frames, silent, resumed);
			}
			listeners?.Write(data, (int)frames, silent, resumed, pulsesId, pulseData);
		}
		captureClient.ReleaseBuffer(frames);
		return true;
	}

	private void PublishStatus(List<Slot> slots) => _status = slots.Select(s => s.GetStatus()).ToArray();

	/// <summary>
	/// The pulses for the copy or listener that plays them alone, packet by packet. Meanwhile the source plays a silent stream in
	/// which each pulse has its place. To put a pulse into the right packet, this finds how far a frame’s place in that stream is
	/// from its place in the recording, which is the same for every frame: once the last waiting packet is read, the next frame to
	/// leave the stream is the next to be recorded. Windows may mix a packet just between the two counts, so the middle one of the
	/// latest readings is taken.
	/// </summary>
	private sealed class PulseSound
	{
		/// <summary>The readings kept, about a quarter of a second of them: the first pulse comes later than that.</summary>
		private const int Readings = 25;

		private readonly int _channels;
		private readonly long[] _differences = new long[Readings];
		private readonly long[] _sorted = new long[Readings];

		/// <summary>The pulses the readings are of, and how many were taken.</summary>
		private PulsePlayer? _pulses;
		private int _count;
		private float[] _samples = Array.Empty<float>();

		public PulseSound(int channels)
		{
			_channels = channels;
		}

		/// <param name="nextPlace">The end of the last packet read: no other was waiting.</param>
		public void TakeReading(PulsePlayer pulses, ulong nextPlace)
		{
			if (pulses != _pulses)
				_count = 0;
			_pulses = pulses;
			if (pulses.NextFrame is { } next)
				_differences[_count++ % Readings] = next - (long)nextPlace;
		}

		/// <summary>The pulses’ sound for the packet at a place in the recording, in the source’s format; null until that is known.</summary>
		public unsafe float[]? Read(PulsePlayer pulses, ulong place, int frames)
		{
			if (pulses != _pulses || _count == 0)
				return null;
			if (_samples.Length < frames * _channels)
				_samples = new float[frames * _channels];
			var count = Math.Min(_count, Readings);
			Array.Copy(_differences, _sorted, count);
			Array.Sort(_sorted, 0, count);
			fixed (float* samples = _samples)
				pulses.Read((long)place + _sorted[count / 2], samples, frames, _channels);
			return _samples;
		}
	}

	/// <summary>
	/// One copy and its state: being opened, open, or waiting to be opened again after a failure. It opens and closes in the
	/// background, as either can take longer than the other copies’ buffers last.
	/// </summary>
	private sealed class Slot
	{
		/// <summary>Runs from when the copy began to open, and from when it failed. The PC’s clock would not do: it can be set back.</summary>
		private readonly Stopwatch _sinceChange = new();

		private Task<TargetStream>? _opening;
		private TargetStream? _stream;
		private string? _problem;
		private int _delayMilliseconds;
		private long _dropouts;

		/// <summary>
		/// True from opening until the first write: the copy has played nothing yet, so its empty buffer is filled as after a pause,
		/// and is not counted as a dropout.
		/// </summary>
		private bool _justOpened;

		public Slot(string deviceId)
		{
			DeviceId = deviceId;
		}

		public string DeviceId { get; }

		public void SetDelay(int milliseconds)
		{
			_delayMilliseconds = milliseconds;
			_stream?.SetDelay(milliseconds);
		}

		/// <summary>Starts opening the copy, unless it is open already or has just failed, and takes it over once it has opened.</summary>
		public void OpenIfDue(Func<string, IMMDevice> getDevice, WaveFormatExtensible format, long sourcePeriod)
		{
			if (_opening is { IsCompleted: true } opening)
			{
				_opening = null;
				if (opening.Exception?.InnerException is { } failure)
				{
					Fail(AudioDevices.Explain(failure));
				}
				else
				{
					_stream = opening.Result;
					_stream.SetDelay(_delayMilliseconds);
					_problem = null;
					_justOpened = true;
				}
			}
			if (_stream is not null || _opening is not null || _problem is not null && _sinceChange.Elapsed < RetryDelay)
				return;
			_sinceChange.Restart();
			_opening = Task.Run(() => new TargetStream(getDevice(DeviceId), format, sourcePeriod));
		}

		public void Write(IntPtr data, int frames, bool silent, bool resumed)
		{
			if (_stream is null)
				return;
			try
			{
				_stream.Write(data, frames, silent, resumed || _justOpened);
				_justOpened = false;
			}
			catch (Exception ex) when (AudioDevices.IsDeviceError(ex))
			{
				// Usually the device was unplugged: the other copies keep playing, and this one is opened again later.
				Fail(AudioDevices.Explain(ex));
			}
		}

		/// <summary>Closes the copy, or one still being opened once it has opened.</summary>
		public void Close()
		{
			if (_stream is { } stream)
			{
				_stream = null;
				_dropouts += stream.Dropouts;
				Task.Run(stream.Dispose);
			}
			_opening?.ContinueWith(t => t.Result.Dispose(), TaskContinuationOptions.OnlyOnRanToCompletion);
			_opening = null;
		}

		private void Fail(string problem)
		{
			Close();
			_problem = problem;
			_sinceChange.Restart();
		}

		public TargetStatus GetStatus()
		{
			var waiting = _problem is null && _opening is not null && _sinceChange.Elapsed > OpeningTime;
			return new()
			{
				DeviceId = DeviceId,
				Playing = _stream is not null,
				Problem = waiting ? "Windows is still opening it." : _problem,
				IsWaiting = waiting,
				BufferMilliseconds = _stream?.BufferMilliseconds ?? 0,
				SpeedPartsPerMillion = _stream?.SpeedPartsPerMillion ?? 0,
				Dropouts = _dropouts + (_stream?.Dropouts ?? 0),
			};
		}
	}
}
