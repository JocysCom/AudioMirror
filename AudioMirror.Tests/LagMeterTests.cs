using JocysCom.AudioMirror.Audio;
using static JocysCom.AudioMirror.Audio.CoreAudio;

namespace JocysCom.AudioMirror.Tests;

/// <summary>
/// The lag measurement’s search, run on made-up recordings: chirps put into noise at known times, in packets timed as Windows
/// times a microphone’s. No device plays or records.
/// </summary>
[TestClass]
public class LagMeterTests
{
	private const int Rate = 48000;
	private const int PacketFrames = 480;

	/// <summary>Any counter time: the recording’s first packet.</summary>
	private const long RecordingStart = 5_000_000_000;

	[TestMethod]
	public void FindsAChirpInNoise()
	{
		const int rate = 16000;
		var chirp = Pulse.Chirps(1).CreateSound(rate);
		var recording = Noise(rate, 0.05f, seed: 1);
		// At a fifth of its loudness, as a microphone a little away from an earbud hears it: below the noise’s peaks.
		Insert(recording, chirp, 5000, 0.2f);
		CollectionAssert.AreEqual(new[] { 5000 }, LagMeter.FindChirps(recording, 0, recording.Length - chirp.Length, chirp));
	}

	[TestMethod]
	public void FindsNoChirpInNoiseAlone()
	{
		const int rate = 16000;
		var chirp = Pulse.Chirps(1).CreateSound(rate);
		var recording = Noise(rate, 0.05f, seed: 1);
		var found = LagMeter.FindChirps(recording, 0, recording.Length - chirp.Length, chirp);
		Assert.AreEqual(0, found.Count, "Noise counted as a chirp.");
	}

	/// <summary>Each chirp is heard 234.5 ms after the device’s clock played it; some packets come without a valid time.</summary>
	[TestMethod]
	public void MeasuresTheLagByThePacketTimes()
	{
		var lags = Measure(0.2345, heardFrom: 0);
		Assert.AreEqual(LagMeter.DefaultChirps, lags.Length);
		foreach (var lag in lags)
			Assert.AreEqual(234.5, lag!.Value, 0.5);
		Assert.AreEqual(234.5, LagMeter.Median(lags), 0.5);
	}

	/// <summary>
	/// The copies get a sound up to 20 ms before the source plays it, so wired headphones can be heard a little before they are
	/// due: that is no lag.
	/// </summary>
	[TestMethod]
	public void SoundHeardBeforeItIsDueHasNoLag()
	{
		var lags = Measure(-0.02, heardFrom: 0);
		CollectionAssert.AreEqual(Enumerable.Repeat((double?)0, LagMeter.DefaultChirps).ToArray(), lags);
	}

	/// <summary>
	/// A room echoes each chirp again and again, every echo as far from the next chirp’s as the chirps are apart: the chirps
	/// themselves give the lag.
	/// </summary>
	[TestMethod]
	public void EchoesAreNoChirps()
	{
		var chirps = Pulse.Chirps(LagMeter.DefaultChirps);
		var sound = chirps.CreateSound(Rate);
		var samples = Noise(Rate * 8, 0.0001f, seed: 4);
		for (var k = 0; k < chirps.Count; k++)
		{
			for (var echo = 0; echo < 4; echo++)
				Insert(samples, sound, (int)((chirps.StartSeconds(k) + 0.2345 + 0.15 * echo) * Rate), 0.5f / (1 << echo));
		}
		foreach (var lag in Record(samples).FindLags(Starts(chirps)))
			Assert.AreEqual(234.5, lag!.Value, 0.5);
	}

	/// <summary>A device starting up misses the first two chirps: the others keep their own lags, not those of earlier chirps.</summary>
	[TestMethod]
	public void AMissedChirpMovesNoOther()
	{
		var lags = Measure(0.2345, heardFrom: 2);
		Assert.IsNull(lags[0]);
		Assert.IsNull(lags[1]);
		foreach (var lag in lags.Skip(2))
			Assert.AreEqual(234.5, lag!.Value, 0.5);
	}

	/// <summary>
	/// A lag longer than the gap between chirps, with the first chirp missed: each chirp heard comes after the next one or two
	/// played, and is still paired with its own. One longer than Audio Mirror lines up is measured too, for the window to say so.
	/// </summary>
	[TestMethod]
	[DataRow(1.2345)]
	[DataRow(2.2345)]
	public void TellsALagLongerThanAGap(double seconds)
	{
		var lags = Measure(seconds, heardFrom: 1);
		Assert.IsNull(lags[0]);
		foreach (var lag in lags.Skip(1))
			Assert.AreEqual(1000 * seconds, lag!.Value, 0.5);
	}

	/// <summary>
	/// Music plays while a lag is measured, and has sounds that match a chirp a little: two of them can fit by chance when the
	/// microphone hears no chirps at all. So three chirps at least, and most of those played, have to fit.
	/// </summary>
	[TestMethod]
	[DataRow(5, 2, false)]
	[DataRow(5, 3, true)]
	[DataRow(6, 3, false)]
	[DataRow(6, 4, true)]
	[DataRow(3, 2, false)]
	[DataRow(3, 3, true)]
	public void MostOfTheChirpsHaveToBeHeard(int played, int heard, bool measured)
	{
		var starts = Starts(Pulse.Chirps(played));
		var lags = LagMeter.Pair(starts, starts.Skip(played - heard).Select(s => s + 3_000_000).ToArray());
		var expected = Enumerable.Range(0, played).Select(k => k < played - heard ? (long?)null : 3_000_000).ToArray();
		CollectionAssert.AreEqual(measured ? expected : null, lags);
	}

	/// <summary>Chirps heard at two lags, as from two devices near the microphone: which one is the device’s is not known.</summary>
	[TestMethod]
	public void TwoLagsThatFitAsWellGiveNone()
	{
		var starts = Starts(Pulse.Chirps(LagMeter.DefaultChirps));
		Assert.IsNull(LagMeter.Pair(starts, starts.SelectMany(s => new[] { s + 100 * REFTIMES_PER_MILLISEC, s + 300 * REFTIMES_PER_MILLISEC }).ToArray()));
	}

	/// <summary>The chirps asked for and no more, each gap 50 ms longer than the one before; the beeps go on until stopped.</summary>
	[TestMethod]
	public void PlaysTheChirpsAskedForAndNoMore()
	{
		var chirps = Pulse.Chirps(3);
		var sound = chirps.CreateSound(Rate);
		for (var k = 0; k < 3; k++)
			Assert.AreEqual(sound[100], chirps.SampleAt(chirps.StartFrame(k, Rate) + 100, Rate, sound), $"Chirp {k} did not play.");
		Assert.AreEqual(0f, chirps.SampleAt(chirps.StartFrame(3, Rate) + 100, Rate, sound), "A fourth chirp played.");
		Assert.AreEqual(0f, chirps.SampleAt(chirps.StartFrame(0, Rate) - 1, Rate, sound), "Sound came before the first chirp.");
		for (var k = 0; k < 2; k++)
			Assert.AreEqual(0.8 + 0.05 * k, chirps.StartSeconds(k + 1) - chirps.StartSeconds(k), 1e-9);
		var beep = Pulse.Beep.CreateSound(Rate);
		Assert.AreEqual(beep[100], Pulse.Beep.SampleAt(Pulse.Beep.StartFrame(1000, Rate) + 100, Rate, beep), "The beeps stopped.");
	}

	[TestMethod]
	public void SaysWhenNoChirpIsHeard()
	{
		var recording = Record(Noise(Rate * 6, 0.01f, seed: 3));
		var starts = new[] { RecordingStart + REFTIMES_PER_SEC };
		Assert.ThrowsExactly<LagException>(() => recording.FindLags(starts));
	}

	[TestMethod]
	public void SaysWhenTheMicrophoneRecordedNothing()
	{
		var recording = new LagMeter.Recording(Rate);
		Assert.ThrowsExactly<LagException>(() => recording.FindLags(new[] { RecordingStart }));
	}

	/// <summary>
	/// The lags found in a made-up recording of the usual chirps, each heard the lag after it played, from one of them on: those
	/// before are missed, as by a device starting up.
	/// </summary>
	private static double?[] Measure(double lag, int heardFrom)
	{
		var chirps = Pulse.Chirps(LagMeter.DefaultChirps);
		var sound = chirps.CreateSound(Rate);
		var samples = Noise(Rate * 8, 0.01f, seed: 2);
		for (var k = heardFrom; k < chirps.Count; k++)
			Insert(samples, sound, (int)((chirps.StartSeconds(k) + lag) * Rate), 0.5f);
		return Record(samples).FindLags(Starts(chirps));
	}

	/// <summary>When each chirp plays, by the recording’s clock.</summary>
	private static long[] Starts(Pulse chirps)
		=> Enumerable.Range(0, chirps.Count)
			.Select(k => RecordingStart + (long)(chirps.StartSeconds(k) * REFTIMES_PER_SEC)).ToArray();

	/// <summary>
	/// The samples in 10 ms packets, each timed from the recording’s start, except every seventh, whose time is not valid.
	/// </summary>
	private static LagMeter.Recording Record(float[] samples)
	{
		var recording = new LagMeter.Recording(Rate);
		for (var p = 0; p < samples.Length / PacketFrames; p++)
		{
			var packet = new float[PacketFrames];
			Array.Copy(samples, p * PacketFrames, packet, 0, PacketFrames);
			long? time = p % 7 == 3 ? null : RecordingStart + p * PacketFrames * REFTIMES_PER_SEC / Rate;
			recording.Add(packet, time);
		}
		return recording;
	}

	private static float[] Noise(int length, float amplitude, int seed)
	{
		var random = new Random(seed);
		var noise = new float[length];
		for (var i = 0; i < length; i++)
			noise[i] = (float)((random.NextDouble() * 2 - 1) * amplitude);
		return noise;
	}

	private static void Insert(float[] recording, float[] sound, int at, float gain)
	{
		for (var i = 0; i < sound.Length; i++)
			recording[at + i] += sound[i] * gain;
	}
}
