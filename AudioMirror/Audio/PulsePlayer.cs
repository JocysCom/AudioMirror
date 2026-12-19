using System.Diagnostics;
using System.Runtime.InteropServices;
using static JocysCom.AudioMirror.Audio.CoreAudio;

namespace JocysCom.AudioMirror.Audio;

/// <summary>
/// Plays a <see cref="Pulse"/> its number of times, on a thread of its own, and tells when each is due by the source’s clock. The
/// source plays it; or one copy or listener alone does, so that no other is heard with it: the source then plays silence for as
/// long, and <see cref="MirrorEngine"/> puts each pulse where the source would have played it into what that one gets. The clock
/// counts the delays Windows knows of. The time from then until the pulse is heard is the lag: mostly a Bluetooth headset’s own
/// buffer, which neither Windows nor any player knows of.
/// </summary>
internal sealed class PulsePlayer : IDisposable
{
	/// <summary>The stream’s buffer: room for the thread waking late.</summary>
	private const long BufferTime = 100 * REFTIMES_PER_MILLISEC;

	private readonly Func<IMMDevice> _getSource;
	private readonly Pulse _pulse;
	private readonly int _laterMilliseconds;
	private readonly ManualResetEvent _stop = new(false);
	private readonly object _lock = new();
	private readonly Thread _thread;
	private volatile bool _ended;

	/// <summary>The stream while it plays, and the frames written to it since it started.</summary>
	private IAudioClient? _client;
	private long _written;

	private int _sampleRate;

	/// <summary>One pulse’s samples, and how loud a copy plays them: as loud as it would the source’s own.</summary>
	private float[] _sound = Array.Empty<float>();
	private volatile float _copyVolume;

	/// <summary>The latest reading of the device’s clock: a frame of the stream and when it played; none while the time is 0.</summary>
	private double _clockFrame;
	private long _clockTime;
	private string? _problem;

	/// <summary>Starts playing at once.</summary>
	/// <param name="getSource">Gets the source.</param>
	/// <param name="laterMilliseconds">How long after the source the copy to time is due: 0 for the source itself.</param>
	/// <param name="copyId">The copy or listener that plays the pulses alone; null when the source plays them.</param>
	public PulsePlayer(Func<IMMDevice> getSource, Pulse pulse, int laterMilliseconds, string? copyId = null)
	{
		_getSource = getSource;
		_pulse = pulse;
		_laterMilliseconds = laterMilliseconds;
		CopyId = copyId;
		_thread = new Thread(Run) { IsBackground = true, Name = "Audio Mirror pulses" };
		// Core Audio objects are made on this thread, which joins the multithreaded COM apartment: the audio thread, which is in it
		// too, reads the stream’s place.
		_thread.SetApartmentState(ApartmentState.MTA);
		_thread.Start();
	}

	/// <summary>The copy or listener that plays the pulses alone; null when the source plays them.</summary>
	public string? CopyId { get; }

	/// <summary>True until the stream on the source has ended, even between pulses.</summary>
	public bool IsPlaying => !_ended;

	/// <summary>Null while the pulses play; otherwise why they do not.</summary>
	public string? Problem
	{
		get { lock (_lock) return _problem; }
	}

	/// <summary>When a pulse, or the copy of it, is due, in the units of <see cref="Now"/>; null until the source plays.</summary>
	public long? TimeOf(int index)
	{
		lock (_lock)
		{
			if (_clockTime == 0)
				return null;
			var frames = _pulse.StartFrame(index, _sampleRate) - _clockFrame;
			return _clockTime + (long)(frames * REFTIMES_PER_SEC / _sampleRate) + _laterMilliseconds * REFTIMES_PER_MILLISEC;
		}
	}

	/// <summary>
	/// The frame of the stream that goes into the source’s sound next: every one before it has, and so into a loopback recording of
	/// it. Null while the stream does not play.
	/// </summary>
	public long? NextFrame
	{
		get
		{
			lock (_lock)
			{
				if (_client is null)
					return null;
				_client.GetCurrentPadding(out var padding);
				return _written - padding;
			}
		}
	}

	/// <summary>The sound for the copy from a frame of the stream on: the pulses where they play, and silence between them.</summary>
	public unsafe void Read(long frame, float* samples, int frames, int channels) => Read(frame, samples, frames, channels, _copyVolume);

	/// <summary>The time now, by the counter that Core Audio times streams by, and in its units.</summary>
	public static long Now()
	{
		var ticks = Stopwatch.GetTimestamp();
		var frequency = Stopwatch.Frequency;
		return ticks / frequency * REFTIMES_PER_SEC + ticks % frequency * REFTIMES_PER_SEC / frequency;
	}

	public void Dispose()
	{
		_stop.Set();
		// A thread still stuck in a device call uses the event when it returns, and then ends: Windows frees it when the program
		// ends.
		if (_thread.Join(MirrorEngine.StopWait))
			_stop.Dispose();
	}

	private void Run()
	{
		IAudioClient? client = null;
		IAudioRenderClient? render = null;
		IAudioClock? clock = null;
		IAudioEndpointVolume? volume = null;
		var format = IntPtr.Zero;
		try
		{
			var source = _getSource();
			client = AudioDevices.Activate<IAudioClient>(source);
			volume = AudioDevices.Activate<IAudioEndpointVolume>(source);
			client.GetMixFormat(out format);
			var wave = Marshal.PtrToStructure<WaveFormatExtensible>(format);
			if (!AudioDevices.IsFloat(wave))
				throw new LagException("Windows mixes this device’s sound in a format Audio Mirror cannot play.");
			Marshal.ThrowExceptionForHR(client.Initialize(AudioClientShareMode.Shared, AUDCLNT_STREAMFLAGS_NOPERSIST, BufferTime, 0,
				format, IntPtr.Zero));
			client.GetBufferSize(out var bufferFrames);
			render = AudioDevices.GetService<IAudioRenderClient>(client);
			clock = AudioDevices.GetService<IAudioClock>(client);
			clock.GetFrequency(out var frequency);
			lock (_lock)
			{
				_sampleRate = (int)wave.SamplesPerSec;
				_sound = _pulse.CreateSound(_sampleRate);
				_client = client;
				Fill(client, render, (int)bufferFrames, wave.Channels);
			}
			client.Start();
			while (!_stop.WaitOne(10))
			{
				// The user may turn the source up or down meanwhile.
				_copyVolume = (float)AudioDevices.GetLoopbackVolume(volume);
				clock.GetPosition(out var position, out var time);
				lock (_lock)
				{
					Fill(client, render, (int)bufferFrames, wave.Channels);
					_clockFrame = position * (double)_sampleRate / frequency;
					_clockTime = (long)time;
				}
			}
			client.Stop();
		}
		catch (Exception ex)
		{
			// An error escaping this thread would end the program: the window shows it instead.
			lock (_lock)
				_problem = ex is LagException ? ex.Message : $"The source did not play: {AudioDevices.Explain(ex)}";
		}
		finally
		{
			lock (_lock)
				_client = null;
			AudioDevices.Release(clock);
			AudioDevices.Release(render);
			AudioDevices.Release(client);
			AudioDevices.Release(volume);
			if (format != IntPtr.Zero)
				Marshal.FreeCoTaskMem(format);
			_ended = true;
		}
	}

	/// <summary>Fills the free part of the stream’s buffer: with the pulses, or with silence while a copy plays them.</summary>
	private unsafe void Fill(IAudioClient client, IAudioRenderClient render, int bufferFrames, int channels)
	{
		client.GetCurrentPadding(out var padding);
		var count = bufferFrames - (int)padding;
		if (count <= 0)
			return;
		render.GetBuffer((uint)count, out var buffer);
		if (CopyId is null)
			Read(_written, (float*)buffer, count, channels, 1);
		render.ReleaseBuffer((uint)count, CopyId is null ? 0 : AUDCLNT_BUFFERFLAGS_SILENT);
		_written += count;
	}

	private unsafe void Read(long frame, float* samples, int frames, int channels, float volume)
	{
		for (var f = 0; f < frames; f++)
		{
			var value = _pulse.SampleAt(frame + f, _sampleRate, _sound) * volume;
			for (var c = 0; c < channels; c++)
				samples[f * channels + c] = value;
		}
	}
}
