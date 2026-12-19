using System.Runtime.InteropServices;
using static JocysCom.AudioMirror.Audio.CoreAudio;

namespace JocysCom.AudioMirror.Audio;

/// <summary>Why a device’s lag could not be measured, in words for the user.</summary>
internal sealed class LagException : Exception
{
	public LagException(string message) : base(message)
	{
	}
}

/// <summary>
/// Measures a playback device’s or a listener’s lag with a microphone, as it is in use: chirps reach the device or listener as
/// the source’s sound does, and the microphone records them. The time Windows gives each recorded packet tells when a chirp was
/// heard, and the source’s clock when it was due. The chirps heard are paired with those played by the gaps between them, which
/// all differ: a chirp missed, as a device waking up can miss the first ones, moves no other.
/// </summary>
internal static class LagMeter
{
	/// <summary>The chirps a measurement plays until the user sets another number.</summary>
	public const int DefaultChirps = 5;

	/// <summary>The fewest chirps a measurement plays, and the fewest heard that give a lag: see <see cref="Pair"/>.</summary>
	public const int LeastChirps = 3;

	/// <summary>The most chirps a measurement plays: 20 take about half a minute.</summary>
	public const int MostChirps = 20;

	/// <summary>
	/// The longest lag looked for: half a second beyond what Audio Mirror lines up, so that one too long is reported as too long,
	/// not as chirps unheard.
	/// </summary>
	private const long LongestLag = (LagAlignment.MostLagMilliseconds + 500) * REFTIMES_PER_MILLISEC;

	/// <summary>
	/// How long before it is due a chirp may be heard: the copies get the sound a little before the source plays it, and a copy’s
	/// buffer is reckoned only roughly.
	/// </summary>
	private const long MostEarly = 100 * REFTIMES_PER_MILLISEC;

	/// <summary>
	/// How far from where the lag puts it a chirp may be heard: a headset’s lag wavers a little, and a listener’s more, as its
	/// packets come unevenly. Any two gaps between chirps differ by 50 ms or more, so within this none is taken for another.
	/// </summary>
	private const long Leeway = 20 * REFTIMES_PER_MILLISEC;

	/// <summary>Recording goes on this long after the longest lag: the chirp’s length and the microphone’s buffer.</summary>
	private const long RecordAfter = 200 * REFTIMES_PER_MILLISEC;

	/// <summary>The microphone’s buffer: room for the thread waking late.</summary>
	private const long RecordBufferTime = REFTIMES_PER_SEC;

	/// <summary>The recording is searched at about this rate: enough for the chirps’ highest pitch, and quick.</summary>
	private const int SearchRate = 16000;

	/// <summary>A chirp counts as heard where it matches the recording this many times better than the typical match.</summary>
	internal const double MinimumClarity = 10;

	/// <summary>
	/// The time round a chirp, in chirp lengths, in which no other can be heard: 0.6 s, as chirps start 0.8 s apart or more.
	/// </summary>
	private const int ChirpLengthsAlone = 6;

	/// <summary>Plays the chirps and returns each one’s lag in milliseconds, in the order played: null if not heard.</summary>
	/// <param name="play">Plays pulses on the device or listener, and tells when it is due to play each.</param>
	/// <exception cref="LagException">
	/// No chirp was heard, those heard did not fit those played, or a device did not play or record.
	/// </exception>
	public static double?[] Measure(Func<Pulse, PulsePlayer> play, string microphoneId, int count, CancellationToken cancel)
	{
		var recorder = AudioDevices.Activate<IAudioClient>(AudioDevices.GetDevice(microphoneId));
		IAudioCaptureClient? capture = null;
		recorder.GetMixFormat(out var format);
		try
		{
			var wave = Marshal.PtrToStructure<WaveFormatExtensible>(format);
			if (!AudioDevices.IsFloat(wave))
				throw new LagException("Windows records the microphone in a format Audio Mirror cannot read.");
			Marshal.ThrowExceptionForHR(recorder.Initialize(AudioClientShareMode.Shared, 0, RecordBufferTime, 0, format, IntPtr.Zero));
			capture = AudioDevices.GetService<IAudioCaptureClient>(recorder);
			var recording = new Recording((int)wave.SamplesPerSec);
			recorder.Start();
			long[] starts;
			using (var chirps = play(Pulse.Chirps(count)))
			{
				while (true)
				{
					cancel.ThrowIfCancellationRequested();
					Thread.Sleep(10);
					recording.Read(capture, wave.Channels);
					if (chirps.Problem is { } problem)
						throw new LagException(problem);
					if (chirps.TimeOf(count - 1) is { } last && PulsePlayer.Now() > last + LongestLag + RecordAfter)
						break;
				}
				starts = Enumerable.Range(0, count).Select(k => chirps.TimeOf(k)!.Value).ToArray();
			}
			recorder.Stop();
			return recording.FindLags(starts);
		}
		finally
		{
			AudioDevices.Release(capture);
			AudioDevices.Release(recorder);
			Marshal.FreeCoTaskMem(format);
		}
	}

	/// <summary>The lag the chirps heard give, in milliseconds: the middle one of theirs.</summary>
	public static double Median(IEnumerable<double?> lags)
	{
		var heard = lags.Where(l => l is not null).Select(l => l!.Value).OrderBy(l => l).ToList();
		return heard[heard.Count / 2];
	}

	/// <summary>
	/// Where the chirp is heard in the recording, searched from one index up to another: the place that matches best, then the
	/// best one far enough from it for another chirp, and so on, while they match at least <see cref="MinimumClarity"/> times
	/// better than the typical place. What matches nearer is the chirp’s echo in the room, or its edge: echoes are as far apart as
	/// the chirps are, so they would fit those played just as well, at a longer lag.
	/// </summary>
	public static List<int> FindChirps(float[] recording, int from, int to, float[] chirp)
	{
		var scores = new double[to - from];
		for (var i = from; i < to; i++)
		{
			double sum = 0;
			for (var n = 0; n < chirp.Length; n++)
				sum += recording[i + n] * chirp[n];
			scores[i - from] = Math.Abs(sum);
		}
		var sorted = (double[])scores.Clone();
		Array.Sort(sorted);
		var clear = MinimumClarity * sorted[sorted.Length / 2];
		var alone = ChirpLengthsAlone * chirp.Length;
		var found = new List<int>();
		while (true)
		{
			var best = Array.IndexOf(scores, scores.Max());
			if (scores[best] <= clear)
				break;
			found.Add(from + best);
			var start = Math.Max(0, best - alone);
			Array.Clear(scores, start, Math.Min(scores.Length, best + alone) - start);
		}
		found.Sort();
		return found;
	}

	/// <summary>
	/// Pairs the chirps heard with those played, at the lag up to <see cref="LongestLag"/> where the most fit, each within
	/// <see cref="Leeway"/>: each chirp heard, paired with each one played, offers a lag. As no two gaps between chirps are the
	/// same, a lag that pairs chirps with the wrong ones fits one, or two where one gap is as long as two others together, as
	/// among many chirps.
	/// </summary>
	/// <param name="starts">When each chirp was due, in the units of <see cref="PulsePlayer.Now"/>, as every time here.</param>
	/// <param name="heard">When each chirp was heard.</param>
	/// <returns>
	/// Each played chirp’s lag, null for one not heard; null when another lag fits as many, so that which chirp was which is not
	/// known, or when no more than half the chirps fit: music the microphone hears has sounds that match a chirp a little, and a
	/// few of them fit by chance.
	/// </returns>
	internal static long?[]? Pair(IReadOnlyList<long> starts, IReadOnlyList<long> heard)
	{
		long?[]? best = null;
		var bestCount = 0;
		long bestLag = 0;
		var unsure = false;
		foreach (var lag in heard.SelectMany(h => starts.Select(s => h - s)).Where(l => l >= -MostEarly && l <= LongestLag))
		{
			var pairs = starts
				.Select(s => heard.Where(h => Math.Abs(h - s - lag) <= Leeway).Select(h => (long?)(h - s)).FirstOrDefault())
				.ToArray();
			var count = pairs.Count(p => p is not null);
			if (count > bestCount)
				(best, bestCount, bestLag, unsure) = (pairs, count, lag, false);
			else if (count == bestCount && Math.Abs(lag - bestLag) > 2 * Leeway)
				unsure = true;
		}
		return unsure || bestCount < LeastChirps || 2 * bestCount <= starts.Count ? null : best;
	}

	/// <summary>The microphone’s sound, one sample per frame with the channels averaged, and the times Windows gave its packets.</summary>
	internal sealed class Recording
	{
		private readonly int _rate;
		private readonly List<float> _samples = new();
		private readonly List<(int Index, long Time)> _packets = new();

		public Recording(int rate)
		{
			_rate = rate;
		}

		/// <summary>Adds a packet’s samples and, when Windows gave a valid one, the time its first sample was recorded.</summary>
		public void Add(float[] samples, long? time)
		{
			if (time is { } t)
				_packets.Add((_samples.Count, t));
			_samples.AddRange(samples);
		}

		/// <summary>Adds the packets waiting in the microphone’s buffer.</summary>
		public unsafe void Read(IAudioCaptureClient capture, int channels)
		{
			while (true)
			{
				capture.GetNextPacketSize(out var next);
				if (next == 0)
					return;
				var hr = capture.GetBuffer(out var data, out var frames, out var flags, out _, out var time);
				if (hr == AUDCLNT_S_BUFFER_EMPTY)
					return;
				Marshal.ThrowExceptionForHR(hr);
				var mono = new float[frames];
				if ((flags & AUDCLNT_BUFFERFLAGS_SILENT) == 0)
				{
					var samples = (float*)data;
					for (var f = 0; f < frames; f++)
					{
						var sum = 0f;
						for (var c = 0; c < channels; c++)
							sum += samples[f * channels + c];
						mono[f] = sum / channels;
					}
				}
				capture.ReleaseBuffer(frames);
				Add(mono, (flags & AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR) == 0 ? (long)time : null);
			}
		}

		/// <summary>Finds the chirps heard, and pairs them with those played: see <see cref="Pair"/>.</summary>
		/// <param name="starts">When each chirp was due, in the units of <see cref="PulsePlayer.Now"/>.</param>
		/// <returns>Each chirp’s lag in milliseconds, in the order played: 0 for one heard early, null for one not heard.</returns>
		public double?[] FindLags(IReadOnlyList<long> starts)
		{
			if (_packets.Count == 0)
				throw new LagException("The microphone recorded nothing. "
					+ "In Windows’ privacy settings, check that apps may use the microphone.");
			// Averaging neighbouring samples lowers the rate for the search: the chirps’ pitches stay well below the new limit.
			var step = Math.Max(1, _rate / SearchRate);
			var reduced = new float[_samples.Count / step];
			for (var i = 0; i < reduced.Length; i++)
			{
				var sum = 0f;
				for (var j = 0; j < step; j++)
					sum += _samples[i * step + j];
				reduced[i] = sum / step;
			}
			var chirp = Pulse.Chirps(starts.Count).CreateSound((int)Math.Round(_rate / (double)step));
			// Wherever a chirp can be heard: from a little before the first was due until the longest lag after the last.
			var from = Math.Max(0, IndexAt(starts[0] - MostEarly) / step);
			var to = Math.Min(reduced.Length - chirp.Length, IndexAt(starts[starts.Count - 1] + LongestLag) / step);
			var heard = to > from ? FindChirps(reduced, from, to, chirp).Select(i => TimeAt(i * step)).ToList() : new List<long>();
			if (heard.Count == 0)
				throw new LagException("The chirps were not heard. "
					+ "Hold the earbud or speaker nearer the microphone, turn its volume up, and try again.");
			var lags = Pair(starts, heard) ?? throw new LagException("The chirps heard did not fit those played: too few were "
				+ "heard, or the lag changed while they played. Measure again, perhaps with more chirps.");
			return lags.Select(l => l is { } lag ? Math.Max(0, lag / (double)REFTIMES_PER_MILLISEC) : (double?)null).ToArray();
		}

		/// <summary>The sample recorded at a time, counted from the last packet recorded at or before it.</summary>
		private int IndexAt(long time)
		{
			var packet = _packets[0];
			foreach (var p in _packets)
			{
				if (p.Time > time)
					break;
				packet = p;
			}
			return packet.Index + (int)((time - packet.Time) * _rate / REFTIMES_PER_SEC);
		}

		/// <summary>When a sample was recorded, counted from the packet that holds it.</summary>
		private long TimeAt(int index)
		{
			var packet = _packets[0];
			foreach (var p in _packets)
			{
				if (p.Index > index)
					break;
				packet = p;
			}
			return packet.Time + (index - packet.Index) * REFTIMES_PER_SEC / _rate;
		}
	}
}
