namespace JocysCom.AudioMirror.Audio;

/// <summary>
/// A short sound played a number of times, or again and again, to measure a device’s lag: a sweep from one pitch to another,
/// faded in and out.
/// </summary>
internal sealed class Pulse
{
	/// <summary>
	/// Chirps for a microphone to hear: a sweep from 1 to 4 kHz, clear in any earbud and microphone, and easy to find in noise.
	/// The first waits a second, as Bluetooth headphones can take that long to start playing after a quiet spell. Each gap is
	/// 50 ms longer than the one before, so no two gaps are the same, which tells the chirps heard from one another, however many
	/// are missed: see <see cref="LagMeter.Pair"/>.
	/// </summary>
	public static Pulse Chirps(int count) => new(lowHertz: 1000, highHertz: 4000, seconds: 0.1, amplitude: 0.5,
		firstSeconds: 1.0, intervalSeconds: 0.8, growSeconds: 0.05, count);

	/// <summary>Beeps for the user to time by ear: one pitch, every second until stopped, quieter than the chirps.</summary>
	public static readonly Pulse Beep = new(lowHertz: 1000, highHertz: 1000, seconds: 0.05, amplitude: 0.2,
		firstSeconds: 0.5, intervalSeconds: 1.0, growSeconds: 0, count: int.MaxValue);

	private readonly double _lowHertz;
	private readonly double _highHertz;

	/// <summary>How long each pulse sounds.</summary>
	private readonly double _seconds;

	/// <summary>How loud the pulse is, from 0 to 1, before the device’s volume.</summary>
	private readonly double _amplitude;

	/// <summary>When the first pulse starts, after the stream starts.</summary>
	private readonly double _firstSeconds;

	/// <summary>The gap from the first pulse to the second.</summary>
	private readonly double _intervalSeconds;

	/// <summary>How much longer each gap is than the one before.</summary>
	private readonly double _growSeconds;

	private Pulse(double lowHertz, double highHertz, double seconds, double amplitude, double firstSeconds, double intervalSeconds,
		double growSeconds, int count)
	{
		_lowHertz = lowHertz;
		_highHertz = highHertz;
		_seconds = seconds;
		_amplitude = amplitude;
		_firstSeconds = firstSeconds;
		_intervalSeconds = intervalSeconds;
		_growSeconds = growSeconds;
		Count = count;
	}

	/// <summary>How many pulses play.</summary>
	public int Count { get; }

	/// <summary>The gap from the first pulse to the second, in the units of <see cref="PulsePlayer.Now"/>.</summary>
	public long IntervalTime => (long)(_intervalSeconds * CoreAudio.REFTIMES_PER_SEC);

	/// <summary>When a pulse starts, after the stream starts.</summary>
	public double StartSeconds(int index) => _firstSeconds + index * _intervalSeconds + _growSeconds * index * (index - 1) / 2;

	/// <summary>The frame of the stream where a pulse starts.</summary>
	public long StartFrame(int index, int sampleRate)
		=> (long)Math.Round(StartSeconds(index) * sampleRate);

	/// <summary>The sound at a frame of the stream: a pulse’s, as <see cref="CreateSound"/> made it, or silence.</summary>
	public float SampleAt(long frame, int sampleRate, float[] sound)
	{
		// The most pulses that can have started by then, as no gap is shorter than the first; then back to the last that has.
		var index = (int)Math.Max(-1, Math.Min(Count - 1, Math.Floor((frame / (double)sampleRate - _firstSeconds) / _intervalSeconds)));
		while (index >= 0 && StartFrame(index, sampleRate) > frame)
			index--;
		var offset = index < 0 ? -1 : frame - StartFrame(index, sampleRate);
		return offset >= 0 && offset < sound.Length ? sound[offset] : 0;
	}

	/// <summary>One pulse’s samples.</summary>
	public float[] CreateSound(int sampleRate)
	{
		var length = (int)(_seconds * sampleRate);
		var sound = new float[length];
		for (var i = 0; i < length; i++)
		{
			var t = i / (double)sampleRate;
			// The pitch rises evenly from the low one to the high one.
			var phase = 2 * Math.PI * (_lowHertz * t + (_highHertz - _lowHertz) * t * t / (2 * _seconds));
			var fade = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (length - 1));
			sound[i] = (float)(_amplitude * fade * Math.Sin(phase));
		}
		return sound;
	}
}
