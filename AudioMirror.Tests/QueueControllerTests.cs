using JocysCom.AudioMirror.Audio;
using static JocysCom.AudioMirror.Audio.CoreAudio;

namespace JocysCom.AudioMirror.Tests;

/// <summary>
/// Runs the buffer control against simulated devices: a source that sends a 10 ms packet every 10 ms by its own clock, and a
/// target whose audio engine takes 10 ms of sound every 10 ms by another clock, which runs a little fast or slow.
/// </summary>
[TestClass]
public class QueueControllerTests
{
	private const int Rate = 48000;
	private const int Packet = 480;

	/// <summary>The buffer kept for two devices with 10 ms engine periods.</summary>
	private static readonly int TargetFrames = CreateController().TargetFrames;

	[TestMethod]
	public void SizesTheBufferForTheTwoEngines()
	{
		var controller = CreateController();
		Assert.AreEqual(1152, controller.TargetFrames, "One period of each engine and a margin: 10 + 10 + 4 ms.");
		Assert.AreEqual(576, controller.ToleranceFrames, "The longer period and 2 ms: 10 + 2 ms.");
		Assert.AreEqual(240, controller.DeadBandFrames, "Half the longer period.");
		Assert.AreEqual(1872, controller.TargetFor(15), "With 15 ms of delay: 24 + 15 ms.");
	}

	/// <summary>
	/// A source engine period of 20 ms against the device’s 10 ms: an empty buffer’s error, 14 ms, is within the 22 ms tolerance,
	/// but the buffer must still be filled at once, or the copy runs dry again and again.
	/// </summary>
	[TestMethod]
	public void FillsAnEmptyBufferWhenTheSourcePeriodIsLonger()
	{
		var controller = QueueController.ForDevices(Rate, 20 * REFTIMES_PER_MILLISEC, 10 * REFTIMES_PER_MILLISEC);
		const int packet = 960;
		Assert.IsTrue(controller.TargetFrames - packet <= controller.ToleranceFrames, "The case the test is about.");
		var plan = controller.Plan(0, packet, resumed: false);
		Assert.AreEqual((1L, 1L), (controller.Dropouts, controller.Corrections), "An empty buffer is a dropout, and is fixed.");
		Assert.AreEqual(controller.TargetFrames - packet, plan.Silence, "The buffer is filled to the target at once.");
	}

	[TestMethod]
	[DataRow(0.0)]
	[DataRow(100e-6)]
	[DataRow(-100e-6)]
	[DataRow(500e-6)]
	[DataRow(-500e-6)]
	public void HoldsTheBufferWhileTheClocksDrift(double drift)
	{
		var simulation = new Simulation(drift);
		simulation.Run(300);
		Assert.AreEqual(0, simulation.Underruns, "The copy ran out of sound.");
		Assert.AreEqual(0L, simulation.Controller.Corrections, "The buffer needed a skip or an inserted silence.");
		var error = simulation.MeanErrorMilliseconds(60, 300);
		Assert.IsTrue(Math.Abs(error) <= 6, $"The buffer was {error:0.00} ms off on average.");
		// The source sends 1 / (1 + drift) frames for each frame the faster device clock plays.
		Assert.AreEqual(1 / (1 + drift) - 1, simulation.Controller.Drift, 2e-6, "The measured drift.");
		Assert.AreEqual(1 / (1 + drift), simulation.MeanRatio(60, 300), 5e-6, "The copy's speed.");
	}

	[TestMethod]
	[DataRow(100e-6)]
	[DataRow(-100e-6)]
	public void ToleratesALateAudioThread(double drift)
	{
		var simulation = new Simulation(drift);
		// The audio thread wakes up to 3 ms late, three times what Windows usually allows a "Pro Audio" thread.
		simulation.Run(300, jitter: 0.003);
		Assert.AreEqual(0, simulation.Underruns, "The copy ran out of sound.");
		Assert.AreEqual(0L, simulation.Controller.Corrections, "The buffer needed a skip or an inserted silence.");
	}

	[TestMethod]
	public void RecoversAtOnceAfterAStall()
	{
		var simulation = new Simulation(100e-6);
		// The audio thread is held up for 60 ms, then reads the waiting packets all at once.
		simulation.Run(100, stallAt: 50, stallSeconds: 0.06);
		Assert.IsTrue(simulation.Underruns > 0, "A 60 ms stall should empty a 24 ms buffer.");
		Assert.IsTrue(simulation.Controller.Dropouts > 0, "The empty buffer should count as a dropout.");
		Assert.IsTrue(simulation.Controller.Corrections > 0, "The buffer should be fixed at once.");
		Assert.AreEqual(0, simulation.UnderrunsAfter(50.2), "The copy ran out of sound again after the stall.");
		var error = simulation.MeanErrorMilliseconds(70, 100);
		Assert.IsTrue(Math.Abs(error) <= 6, $"The buffer was {error:0.00} ms off on average after the stall.");
	}

	/// <summary>
	/// With a delay, the copy’s own buffer outlasts an audio thread held up for a while: the sound that waited comes all at once, and
	/// fills it again, so that nothing is heard of it. Sound that does not come any more is replaced by silence.
	/// </summary>
	[TestMethod]
	public void FillsOnlyWhatIsReallyMissing()
	{
		var controller = CreateController();
		controller.SetDelay(100);
		controller.Plan(0, Packet, resumed: true);
		// Held up for 70 ms: seven packets waited.
		for (var buffered = controller.TargetFrames - 7 * Packet; buffered < controller.TargetFrames; buffered += Packet)
			Assert.AreEqual((0, 0), controller.Plan(buffered, Packet, resumed: false), $"{buffered} frames left.");
		Assert.AreEqual((0L, 0L), (controller.Dropouts, controller.Corrections), "Nothing was lost.");
		// 60 ms are gone: the next packet brings nothing back, as the device plays as much meanwhile.
		var left = controller.TargetFrames - 7 * Packet;
		Assert.AreEqual((0, 0), controller.Plan(left, Packet, resumed: false), "The rest may still come.");
		Assert.AreEqual((0, 6 * Packet), controller.Plan(left, Packet, resumed: false), "It does not.");
		Assert.AreEqual((0L, 1L), (controller.Dropouts, controller.Corrections), "One correction, and the copy never ran empty.");
	}

	[TestMethod]
	public void FillsWithSilenceWhenPlaybackResumes()
	{
		var controller = CreateController();
		var plan = controller.Plan(0, Packet, resumed: true);
		Assert.AreEqual(0, plan.Skip);
		Assert.AreEqual(TargetFrames - Packet, plan.Silence);
		Assert.AreEqual(0L, controller.Dropouts, "A pause in playback is not a dropout.");
		Assert.AreEqual(0L, controller.Corrections);
	}

	[TestMethod]
	[DataRow(10, true, false, "The packets come every 10 ms.")]
	[DataRow(60, true, false, "The thread was held up for a moment: the sound waited for it, and none is missing.")]
	[DataRow(60, false, true, "Windows stopped the source for a moment: that much time passed without sound.")]
	[DataRow(10, false, false, "A break in the count alone is no pause: the sound came in time.")]
	[DataRow(100, true, true, "The source’s buffer holds no more: some sound is lost.")]
	public void TellsAPauseInPlaybackFromAThreadHeldUp(int gap, bool followsOn, bool pause, string why)
		=> Assert.AreEqual(pause, MirrorEngine.IsPause(TimeSpan.FromMilliseconds(gap), followsOn), why);

	[TestMethod]
	public void SkipsTheOldestSoundWhenTooMuchIsBuffered()
	{
		var controller = CreateController();
		var plan = controller.Plan(TargetFrames + 200, Packet, resumed: false);
		Assert.AreEqual(Packet, plan.Skip, "The whole packet is skipped: the buffer is already full enough.");
		Assert.AreEqual(0, plan.Silence);
		plan = controller.Plan(TargetFrames - 200, Packet, resumed: false);
		Assert.AreEqual(0, plan.Skip, "An error within the tolerance is left to the speed control.");
	}

	/// <summary>
	/// A new delay adds or skips just the difference, whatever the buffer holds then: where the copy plays within its tolerance
	/// stays, and a change is no correction.
	/// </summary>
	[TestMethod]
	public void MovesTheSoundByExactlyTheNewDelay()
	{
		var controller = CreateController();
		var buffered = TargetFrames - Packet + 100;
		controller.SetDelay(100);
		Assert.AreEqual((0, 4800), Plan(), "100 ms more.");
		buffered += 4800;
		Assert.AreEqual((0, 0), Plan(), "Once.");
		controller.SetDelay(85);
		controller.SetDelay(79);
		// Two new delays before the next packet, and more than a packet to skip.
		foreach (var skip in new[] { Packet, Packet, 21 * 48 - 2 * Packet, 0 })
		{
			Assert.AreEqual((skip, 0), Plan());
			buffered -= skip;
		}
		Assert.AreEqual((0L, 0L), (controller.Dropouts, controller.Corrections));
		controller.SetDelay(0);
		Assert.AreEqual((0, TargetFrames - Packet), controller.Plan(0, Packet, resumed: true),
			"After a pause the copy starts with the new delay.");
		buffered = TargetFrames - Packet;
		Assert.AreEqual((0, 0), Plan(), "Nothing is left of the change.");

		(int Skip, int Silence) Plan() => controller.Plan(buffered, Packet, resumed: false);
	}

	[TestMethod]
	public void KeepsTheSpeedChangeInaudible()
	{
		var controller = CreateController();
		var played = 0.0;
		for (var i = 0; i < 1000; i++)
			controller.Observe(TargetFrames * 10, Packet, played += Packet);
		Assert.AreEqual(1 + QueueController.MaxSpeedChange, controller.Ratio, 1e-12);
		for (var i = 0; i < 1000; i++)
			controller.Observe(0, Packet, played += Packet);
		Assert.AreEqual(1 - QueueController.MaxSpeedChange, controller.Ratio, 1e-12);
	}

	[TestMethod]
	public void DriftMeterFindsTheRate()
	{
		var meter = new DriftMeter(30);
		// 480 frames arrive each time the device’s clock advances by 9.99 ms: 48 048 frames per second of that clock.
		for (var i = 1; i <= 1000; i++)
			meter.Add(i * 0.00999, 480);
		Assert.AreEqual(480 / 0.00999, meter.Slope, 1e-6);
		Assert.AreEqual(9.99 - 0.00999, meter.Seconds, 1e-9);
		meter.Reset();
		Assert.AreEqual(0, meter.Seconds);
	}

	/// <summary>The controller for two devices with 10 ms engine periods, as most are.</summary>
	private static QueueController CreateController()
		=> QueueController.ForDevices(Rate, 10 * REFTIMES_PER_MILLISEC, 10 * REFTIMES_PER_MILLISEC);

	private sealed class Simulation
	{
		private readonly double _drift;
		private readonly Random _random = new(1);
		private readonly List<double> _underrunTimes = new();
		private readonly List<(double Time, double ErrorMilliseconds, double Ratio)> _samples = new();

		/// <param name="drift">How much faster the target’s clock runs than the source’s: 100e-6 is 100 parts per million.</param>
		public Simulation(double drift)
		{
			_drift = drift;
			Controller = CreateController();
		}

		public QueueController Controller { get; }

		public int Underruns => _underrunTimes.Count;

		/// <param name="seconds">Length of the simulation.</param>
		/// <param name="stallAt">Time at which the audio thread is held up; negative for none.</param>
		/// <param name="stallSeconds">How long the audio thread is held up.</param>
		/// <param name="jitter">Up to how late the audio thread reads each packet, in seconds: Windows wakes it a little late.</param>
		public void Run(double seconds, double stallAt = -1, double stallSeconds = 0, double jitter = 0.001)
		{
			var sourcePeriod = Packet / (double)Rate;
			var targetPeriod = sourcePeriod / (1 + _drift);
			// The copy starts with the first packet, which fills the buffer with silence.
			double buffered = TargetFrames;
			var nextPass = 0.0037;
			var lastArrival = 0.0;
			for (var k = 1; ; k++)
			{
				var ready = k * sourcePeriod;
				var arrival = ready + _random.NextDouble() * jitter;
				if (stallAt >= 0 && ready >= stallAt && ready < stallAt + stallSeconds)
					arrival = stallAt + stallSeconds;
				arrival = Math.Max(arrival, lastArrival);
				if (arrival > seconds)
					break;
				// The target’s engine takes one period of sound at each of its passes, at the speed the controller set.
				for (; nextPass <= arrival; nextPass += targetPeriod)
				{
					var take = Packet * Controller.Ratio;
					if (buffered < take)
					{
						_underrunTimes.Add(nextPass);
						buffered = 0;
					}
					else
					{
						buffered -= take;
					}
				}
				var before = (int)buffered;
				var plan = Controller.Plan(before, Packet, resumed: false);
				var written = plan.Silence + Packet - plan.Skip;
				buffered += written;
				// The device’s play position runs by its own clock, whatever speed the controller sets.
				var played = arrival * Rate * (1 + _drift);
				Controller.Observe(before + written, Packet, played);
				_samples.Add((arrival, (before + written - TargetFrames) * 1000.0 / Rate, Controller.Ratio));
				lastArrival = arrival;
			}
		}

		public double MeanErrorMilliseconds(double from, double to)
			=> _samples.Where(s => s.Time >= from && s.Time < to).Average(s => s.ErrorMilliseconds);

		public double MeanRatio(double from, double to)
			=> _samples.Where(s => s.Time >= from && s.Time < to).Average(s => s.Ratio);

		public int UnderrunsAfter(double time)
			=> _underrunTimes.Count(t => t >= time);
	}
}
