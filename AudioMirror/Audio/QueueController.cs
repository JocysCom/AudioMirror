using static JocysCom.AudioMirror.Audio.CoreAudio;

namespace JocysCom.AudioMirror.Audio;

/// <summary>
/// Keeps one copy’s buffered audio at a fixed length. The speed of the copy follows the measured drift between the source’s
/// clock and the device’s clock, a small extra change pulls the buffer back when it wanders, and a skip or an inserted silence
/// fixes a large error at once, such as when sound was lost or playback starts again.
/// </summary>
internal sealed class QueueController
{
	/// <summary>Largest speed change: 0.2 %, a pitch change of about 3.5 cents, which nobody hears.</summary>
	public const double MaxSpeedChange = 0.002;

	/// <summary>How fast a buffer error beyond the dead band is corrected, per second.</summary>
	private const double LevelGain = 0.2;

	/// <summary>Time over which the buffer is averaged.</summary>
	private const double AverageSeconds = 1.0;

	/// <summary>Device time over which the drift is measured; older measurements fade out.</summary>
	private const double DriftSeconds = 30.0;

	/// <summary>Device time the drift must be measured for, after a start or a pause, before it replaces the last value.</summary>
	private const double MinimumDriftSeconds = 3.0;

	/// <summary>
	/// Device time ignored by the drift measurement after a start or a pause: the first packets come unevenly, and a device’s play
	/// position may start late, which would look like a clock running fast or slow.
	/// </summary>
	private const double SettleSeconds = 1.0;

	/// <summary>Margin above the two engine periods, for the audio thread waking a little late.</summary>
	private const long MarginTime = 4 * REFTIMES_PER_MILLISEC;

	/// <summary>How far beyond one engine period the buffer may stray before it is fixed at once.</summary>
	private const long ToleranceTime = 2 * REFTIMES_PER_MILLISEC;

	private readonly DriftMeter _meter = new(DriftSeconds);

	/// <summary>Frames to keep buffered right after each write while the copy has no extra delay.</summary>
	private readonly int _leastFrames;

	private bool _hasAverage;
	private double _measureFrom = double.NaN;

	/// <summary>Frames of silence still to add for a new delay, or below 0, frames to skip.</summary>
	private int _change;

	/// <summary>Frames that were missing from the buffer at the packet before, beyond the tolerance; 0 for none.</summary>
	private int _missing;

	/// <summary>
	/// False after a start, a pause or a correction, until the buffer first reaches the target: until then the whole error is
	/// corrected, so the buffer settles at the target instead of at the edge of the dead band.
	/// </summary>
	private bool _settled;

	/// <param name="sampleRate">Frames per second of the copied stream.</param>
	/// <param name="leastFrames">Frames to keep buffered right after each write while the copy has no extra delay.</param>
	/// <param name="toleranceFrames">Error above which a skip or a silence corrects the buffer at once.</param>
	/// <param name="deadBandFrames">
	/// Error the speed leaves alone. The device’s engine takes sound in steps of one period, so the buffer seen right after a
	/// write moves by up to a period while the two engines’ cycles slide past each other; correcting that would only shift
	/// the delay back and forth.
	/// </param>
	private QueueController(int sampleRate, int leastFrames, int toleranceFrames, int deadBandFrames)
	{
		SampleRate = sampleRate;
		TargetFrames = _leastFrames = leastFrames;
		ToleranceFrames = toleranceFrames;
		DeadBandFrames = deadBandFrames;
	}

	/// <summary>
	/// The controller for a copy between two devices’ audio engines. It keeps one period of each engine buffered, and a margin for
	/// the audio thread waking a little late: the least buffer that never runs empty when the two engines’ cycles meet.
	/// </summary>
	/// <param name="sourcePeriod">The source engine’s period: how often a packet arrives.</param>
	/// <param name="targetPeriod">The copy’s engine’s period: how often its device takes sound.</param>
	public static QueueController ForDevices(int sampleRate, long sourcePeriod, long targetPeriod)
	{
		var period = Math.Max(sourcePeriod, targetPeriod);
		return new QueueController(sampleRate, ToFrames(sourcePeriod + targetPeriod + MarginTime, sampleRate),
			ToFrames(period + ToleranceTime, sampleRate), ToFrames(period / 2, sampleRate));
	}

	/// <summary>The frames to keep buffered while the copy has an extra delay, to line it up with slower headphones.</summary>
	public int TargetFor(int delayMilliseconds) => _leastFrames + ToFrames(delayMilliseconds * REFTIMES_PER_MILLISEC, SampleRate);

	/// <summary>Converts a Core Audio time to frames.</summary>
	private static int ToFrames(long time, int sampleRate) => (int)(time * sampleRate / REFTIMES_PER_SEC);

	public int SampleRate { get; }

	/// <summary>Frames to keep buffered right after each write.</summary>
	public int TargetFrames { get; private set; }

	public int ToleranceFrames { get; }

	public int DeadBandFrames { get; }

	/// <summary>Speed of the copy: above 1 the device plays the copy faster than normal, which shortens its buffer.</summary>
	public double Ratio { get; private set; } = 1;

	/// <summary>Frames buffered right after a write, averaged.</summary>
	public double AverageFrames { get; private set; }

	/// <summary>How much faster the source sends sound than the device plays it, as measured: 100e-6 is 100 parts per million.</summary>
	public double Drift { get; private set; }

	/// <summary>Times the buffer ran empty while audio was arriving: each one is a short audible gap.</summary>
	public long Dropouts { get; private set; }

	/// <summary>Times a skip or an inserted silence fixed the buffer at once.</summary>
	public long Corrections { get; private set; }

	/// <summary>
	/// Gives the copy another extra delay: the next packets add exactly the difference as silence, or skip it, so that the sound
	/// moves by that much and no more.
	/// </summary>
	public void SetDelay(int milliseconds)
	{
		var frames = TargetFor(milliseconds);
		_change += frames - TargetFrames;
		TargetFrames = frames;
	}

	/// <summary>Decides how to write the next packet.</summary>
	/// <param name="bufferedFrames">Frames still waiting in the device buffer before this write.</param>
	/// <param name="packetFrames">Frames in the packet.</param>
	/// <param name="resumed">True when audio arrives again after a pause, when an empty buffer is expected, not a dropout.</param>
	/// <returns>Frames to skip from the packet’s start, and silent frames to write before it.</returns>
	public (int Skip, int Silence) Plan(int bufferedFrames, int packetFrames, bool resumed)
	{
		var error = bufferedFrames + packetFrames - TargetFrames;
		var missingBefore = _missing;
		_missing = error < -ToleranceFrames ? -error : 0;
		if (resumed)
		{
			// The device played on during the pause while nothing arrived: measure the drift afresh from here.
			_meter.Reset();
			_measureFrom = double.NaN;
			_hasAverage = false;
			_settled = false;
			_change = 0;
			return Correct(error, packetFrames);
		}
		// An empty buffer is always filled at once: when the source’s engine period is the longer one, its error can stay
		// within the tolerance, and the copy would run dry again and again while the speed slowly caught up.
		if (bufferedFrames == 0)
			Dropouts++;
		else if (_change != 0)
			return Change(packetFrames);
		else if (Math.Abs(error) <= ToleranceFrames)
			return (0, 0);
		// After the audio thread was held up, what is missing here waits in the source’s buffer, and each packet read brings some of
		// it: only what the next packet does not bring back is lost, and filled with silence.
		else if (error < 0 && (missingBefore == 0 || missingBefore - _missing >= packetFrames / 2))
			return (0, 0);
		Corrections++;
		_change = 0;
		_hasAverage = false;
		_settled = false;
		return Correct(error, packetFrames);
	}

	/// <summary>Updates the speed after a write.</summary>
	/// <param name="bufferedFrames">Frames buffered right after the write.</param>
	/// <param name="packetFrames">Frames the source sent in the packet, whether or not all were written.</param>
	/// <param name="playedFrames">The device’s play position, in frames at the normal speed: it counts the device’s clock.</param>
	public void Observe(int bufferedFrames, int packetFrames, double playedFrames)
	{
		var seconds = packetFrames / (double)SampleRate;
		if (_hasAverage)
		{
			AverageFrames += (bufferedFrames - AverageFrames) * Math.Min(1, seconds / AverageSeconds);
		}
		else
		{
			AverageFrames = bufferedFrames;
			_hasAverage = true;
		}
		var deviceSeconds = playedFrames / SampleRate;
		if (double.IsNaN(_measureFrom))
			_measureFrom = deviceSeconds + SettleSeconds;
		if (deviceSeconds >= _measureFrom)
			_meter.Add(deviceSeconds, packetFrames);
		if (_meter.Seconds >= MinimumDriftSeconds)
			Drift = _meter.Slope / SampleRate - 1;
		var error = AverageFrames - TargetFrames;
		// Within a millisecond of the target counts as reached.
		if (Math.Abs(error) <= SampleRate / 1000.0)
			_settled = true;
		var band = _settled ? DeadBandFrames : 0;
		var beyond = Math.Max(0, Math.Abs(error) - band) * Math.Sign(error);
		Ratio = 1 + Clamp(Drift + LevelGain * beyond / SampleRate);
	}

	/// <summary>Adds the silence for a new delay at once, or skips as much of it as the packet has.</summary>
	private (int Skip, int Silence) Change(int packetFrames)
	{
		(int Skip, int Silence) plan = (Math.Min(packetFrames, Math.Max(0, -_change)), Math.Max(0, _change));
		var moved = plan.Silence - plan.Skip;
		_change -= moved;
		AverageFrames += moved;
		return plan;
	}

	/// <summary>Skips the start of the packet when too much is buffered, or puts silence before it when too little is.</summary>
	private static (int Skip, int Silence) Correct(int error, int packetFrames)
		=> error > 0 ? (Math.Min(error, packetFrames), 0) : (0, -error);

	private static double Clamp(double value)
		=> Math.Max(-MaxSpeedChange, Math.Min(MaxSpeedChange, value));
}
