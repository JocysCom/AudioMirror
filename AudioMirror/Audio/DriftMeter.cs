namespace JocysCom.AudioMirror.Audio;

/// <summary>
/// Measures how fast the source sends frames by the device’s clock: the slope of the frames received against the device’s
/// play position, fitted by least squares with older points fading out. The copy’s own speed changes do not disturb it,
/// because the play position counts the device’s clock, not the frames the device takes from the buffer.
/// </summary>
internal sealed class DriftMeter
{
	private readonly double _fadeSeconds;
	private bool _started;
	private double _startTime;
	private double _lastTime;
	private double _received;
	private double _weight;
	private double _meanTime;
	private double _meanReceived;
	private double _timeVariance;
	private double _covariance;

	/// <param name="fadeSeconds">Time over which a point’s weight falls to about a third.</param>
	public DriftMeter(double fadeSeconds)
	{
		_fadeSeconds = fadeSeconds;
	}

	/// <summary>Device time measured since the start or the last reset.</summary>
	public double Seconds => _started ? _lastTime - _startTime : 0;

	/// <summary>Frames received per second of the device’s clock; 0 until two points are measured.</summary>
	public double Slope => _timeVariance > 0 ? _covariance / _timeVariance : 0;

	public void Reset() => _started = false;

	/// <param name="deviceSeconds">The device’s play position, in seconds of its clock.</param>
	/// <param name="frames">Frames that arrived from the source since the last call.</param>
	public void Add(double deviceSeconds, int frames)
	{
		if (!_started)
		{
			_started = true;
			_startTime = deviceSeconds;
			_lastTime = deviceSeconds;
			_received = 0;
			_weight = 0;
			_meanTime = 0;
			_meanReceived = 0;
			_timeVariance = 0;
			_covariance = 0;
		}
		_received += frames;
		var time = deviceSeconds - _startTime;
		var fade = Math.Exp(-(deviceSeconds - _lastTime) / _fadeSeconds);
		_lastTime = deviceSeconds;
		// Weighted Welford update: the old points’ weight fades, the new point weighs 1.
		_weight = fade * _weight + 1;
		var timeDelta = time - _meanTime;
		_meanTime += timeDelta / _weight;
		_meanReceived += (_received - _meanReceived) / _weight;
		_timeVariance = fade * _timeVariance + timeDelta * (time - _meanTime);
		_covariance = fade * _covariance + timeDelta * (_received - _meanReceived);
	}
}
