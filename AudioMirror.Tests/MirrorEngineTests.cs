using JocysCom.AudioMirror.Audio;
using static JocysCom.AudioMirror.Audio.CoreAudio;

namespace JocysCom.AudioMirror.Tests;

/// <summary>
/// Copies music between simulated devices and checks every frame they play: what changes on one copy is heard on that copy alone.
/// </summary>
[TestClass]
public class MirrorEngineTests
{
	private const int FramesPerMillisecond = SimulatedAudio.SampleRate / 1000;

	/// <summary>How much later than the source a copy plays with no delay of its own: a period of each device and the margin.</summary>
	private const int Copy = 24;

	private readonly SimulatedAudio _audio = new("source", "a", "b");
	private MirrorEngine? _engine;

	[TestCleanup]
	public void Cleanup()
	{
		_engine?.Dispose();
		_audio.Dispose();
	}

	[TestMethod]
	public void ADeviceThatComesOrGoesLeavesTheOthersPlayingOn()
	{
		_audio.Source.PlaysMusic = true;
		var engine = Start(new TargetConfig("a", 0));
		PassUntilHeard("a");
		var start = Now;
		_audio.Pass(20);
		engine.Set(new[] { new TargetConfig("a", 0), new TargetConfig("b", 100) }, null);
		PassUntilHeard("b");
		var joined = Now;
		_audio.Pass(20);
		_audio.PassUntil(() => StatusOf("a").Playing && StatusOf("b").Playing, "the status");
		Assert.AreEqual((0L, 0L), (StatusOf("a").Dropouts, StatusOf("b").Dropouts), "A copy that starts has not run dry.");
		engine.Set(new[] { new TargetConfig("a", 0) }, null);
		_audio.PassUntil(() => _audio["b"].Played.Last() == 0, "the device to leave");
		var left = Now;
		_audio.Pass(50);
		AssertDelay("a", Copy, start, Now);
		AssertDelay("b", Copy + 100, joined, joined + 20 * SimulatedAudio.Period);
		Assert.IsTrue(_audio["b"].Played.Skip(left).All(s => s == 0), "The one that left plays nothing more.");
		Assert.AreEqual(1, _audio["a"].Opened, "The copy that stayed was never opened again.");
		Assert.AreEqual(1, _audio.Source.Opened, "Nor was the recording.");
	}

	/// <summary>A new delay moves that copy’s sound by exactly the difference, and no other’s.</summary>
	[TestMethod]
	public void ANewDelayMovesThatCopyAlone()
	{
		_audio.Source.PlaysMusic = true;
		var engine = Start(new TargetConfig("a", 0), new TargetConfig("b", 30));
		PassUntilHeard("a");
		PassUntilHeard("b");
		var start = Now;
		var before = start;
		foreach (var delay in new[] { 30, 250, 243, 0, 5 })
		{
			engine.Set(new[] { new TargetConfig("a", 0), new TargetConfig("b", delay) }, null);
			// The longest change, 243 ms, is skipped a packet at a time; then what is in the buffer plays out.
			_audio.Pass(60);
			var settled = Now;
			_audio.Pass(20);
			AssertDelay("b", Copy + delay, settled, Now);
			// A longer delay is heard as one silence of just that length, a shorter one as a jump with no silence.
			var silence = _audio["b"].Played.Skip(before).Take(settled - before).Count(s => s == 0);
			Assert.AreEqual(delay is 250 or 5 ? (delay == 250 ? 220 : 5) * FramesPerMillisecond : 0, silence, $"Silence on the way to {delay} ms.");
			before = settled;
		}
		AssertDelay("a", Copy, start, Now);
		Assert.AreEqual(1, _audio["b"].Opened, "It played on in the same stream.");
	}

	/// <summary>
	/// The audio thread can be held up for a moment, as by a slow device: the sound waits for it in the source’s buffer, so a copy
	/// whose own buffer lasts that long plays on as if nothing had happened.
	/// </summary>
	[TestMethod]
	[DataRow(2)]
	[DataRow(6)]
	[DataRow(9)]
	public void AThreadHeldUpIsNotHeardWhereTheBufferLasts(int periods)
	{
		_audio.Source.PlaysMusic = true;
		Start(new TargetConfig("a", 0), new TargetConfig("b", 100));
		PassUntilHeard("a");
		PassUntilHeard("b");
		var start = Now;
		_audio.Pass(20);
		_audio.HoldUp(periods);
		_audio.Pass(50);
		AssertDelay("b", Copy + 100, start, Now);
	}

	/// <summary>A copy of stereo is stereo: each channel stays in its place.</summary>
	[TestMethod]
	public void LeftAndRightStayApart()
	{
		_audio.Source.PlaysMusic = true;
		Start(new TargetConfig("a", 0), new TargetConfig("b", 100));
		PassUntilHeard("a");
		PassUntilHeard("b");
		_audio.Pass(20);
		Assert.IsTrue(_audio["a"].IsStereo);
		Assert.IsTrue(_audio["b"].IsStereo);
	}

	/// <summary>
	/// Windows can take seconds to open a device, and fails while one is unplugged: either way the others play on, and the device
	/// joins them once it can, with the delay it has by then.
	/// </summary>
	[TestMethod]
	public void ADeviceSlowToOpenOrUnpluggedLeavesTheOthersPlayingOn()
	{
		using var opening = new ManualResetEventSlim();
		_audio["b"].Opening = opening;
		_audio.Source.PlaysMusic = true;
		var engine = Start(new TargetConfig("a", 0), new TargetConfig("b", 0));
		PassUntilHeard("a");
		var start = Now;
		_audio.Pass(50);
		_audio.PassUntil(() => StatusOf("a").Playing, "the status");
		Assert.IsFalse(StatusOf("b").Playing, "It is still being opened.");
		Assert.IsNull(StatusOf("b").Problem, "Which is no fault.");
		_audio.PassUntil(() => StatusOf("b").Problem is not null, "the wait to show");
		Assert.IsTrue(StatusOf("b").IsWaiting, "Nor is it after some seconds.");
		engine.Set(new[] { new TargetConfig("a", 0), new TargetConfig("b", 100) }, null);
		_audio.Pass();
		opening.Set();
		PassUntilHeard("b");
		AssertDelay("b", Copy + 100, Now - SimulatedAudio.Period, Now);
		_audio.PassUntil(() => StatusOf("b") is { Playing: true, Problem: null, IsWaiting: false }, "the wait to clear");
		_audio["b"].Unplugged = true;
		_audio.PassUntil(() => StatusOf("b").Problem is not null, "the fault to show");
		StringAssert.StartsWith(StatusOf("b").Problem, "Windows cannot use it now.");
		Assert.IsFalse(StatusOf("b").IsWaiting);
		Assert.IsFalse(StatusOf("b").Playing);
		_audio["b"].Unplugged = false;
		PassUntilHeard("b");
		AssertDelay("b", Copy + 100, Now - SimulatedAudio.Period, Now);
		_audio.PassUntil(() => StatusOf("b") is { Playing: true, Problem: null }, "the fault to clear");
		AssertDelay("a", Copy, start, Now);
		Assert.AreEqual(1, _audio["a"].Opened);
	}

	/// <summary>
	/// A device that Windows refuses says why, and what to do about it where that is known: never with the exception’s own text.
	/// The others play on, and it joins them once Windows opens it.
	/// </summary>
	[TestMethod]
	[DataRow(AUDCLNT_E_DEVICE_INVALIDATED, "plug one into another hub")]
	[DataRow(AUDCLNT_E_ENDPOINT_CREATE_FAILED, "plug one into another hub")]
	[DataRow(AUDCLNT_E_DEVICE_IN_USE, "close that program")]
	[DataRow(unchecked((int)0x88890008), "0x88890008")]
	public void ARefusedDeviceSaysWhatToDo(int code, string said)
	{
		_audio["b"].Error = code;
		_audio.Source.PlaysMusic = true;
		Start(new TargetConfig("a", 0), new TargetConfig("b", 0));
		PassUntilHeard("a");
		var start = Now;
		_audio.PassUntil(() => StatusOf("b").Problem is not null, "the fault to show");
		StringAssert.Contains(StatusOf("b").Problem, said);
		Assert.IsFalse(StatusOf("b").Problem!.Contains("Not implemented"), StatusOf("b").Problem);
		Assert.AreEqual(1, _audio["b"].Refusals, "It is tried again after some seconds, not all the time.");
		_audio["b"].Error = 0;
		PassUntilHeard("b");
		_audio.PassUntil(() => StatusOf("b") is { Playing: true, Problem: null }, "the fault to clear");
		AssertDelay("a", Copy, start, Now);
	}

	/// <summary>So does a source that Windows refuses.</summary>
	[TestMethod]
	public void ARefusedSourceSaysWhatToDo()
	{
		_audio.Source.Error = AUDCLNT_E_DEVICE_IN_USE;
		_engine = new MirrorEngine("source", new[] { new TargetConfig("a", 0) }, getDevice: _audio.GetDevice);
		_engine.Start();
		_audio.PassUntil(() => _engine.SourceProblem is not null, "the fault to show");
		StringAssert.Contains(_engine.SourceProblem, "close that program");
		_audio.Source.Error = 0;
		_audio.Source.PlaysMusic = true;
		PassUntilHeard("a");
		Assert.IsNull(_engine.SourceProblem);
	}

	/// <summary>
	/// The pulses that measure a copy’s lag play on that copy alone, just where the source would have played them: not on the source
	/// or any other copy, which play on, whether the source plays music or nothing.
	/// </summary>
	[TestMethod]
	[DataRow(true)]
	[DataRow(false)]
	public void PulsesPlayOnTheMeasuredCopyAlone(bool music)
	{
		_audio.Source.PlaysMusic = music;
		var engine = Start(new TargetConfig("a", 0), new TargetConfig("b", 100));
		_audio.PassUntil(() => _audio["a"].Opened == 1 && _audio["b"].Opened == 1, "the copies to open");
		if (music)
		{
			PassUntilHeard("a");
			PassUntilHeard("b");
		}
		var start = Now;
		var pulse = Pulse.Chirps(3);
		using (var pulses = engine.PlayPulses("b", pulse, LagAlignment.CopyMilliseconds + 100))
		{
			_audio.PassUntil(() => pulses.TimeOf(0) is not null, "the pulses to start");
			// Until the third has played.
			_audio.Pass(330);
			AssertPulses("b", pulses, pulse, 1);
		}
		_audio.Pass(50);
		if (music)
		{
			AssertDelay("source", 0, start, Now);
			AssertDelay("a", Copy, start, Now);
			AssertDelay("b", Copy + 100, Now - 10 * SimulatedAudio.Period, Now);
		}
		else
		{
			Assert.IsTrue(_audio.Source.Played.Concat(_audio["a"].Played).All(s => s == 0), "No other plays a sound.");
		}
	}

	/// <summary>Pulses on the source are in its sound, so that the copies get silence for as long, and then its sound again.</summary>
	[TestMethod]
	public void PulsesOnTheSourceAreNotCopied()
	{
		var engine = Start(new TargetConfig("a", 0), new TargetConfig("b", 100));
		_audio.Source.PlaysMusic = true;
		PassUntilHeard("a");
		PassUntilHeard("b");
		var pulse = Pulse.Chirps(2);
		// What the copies have buffered by then still plays.
		var start = Now + 20 * SimulatedAudio.Period;
		using (var pulses = engine.PlayPulses("source", pulse, 0))
		{
			_audio.PassUntil(() => pulses.TimeOf(0) is not null, "the pulses to start");
			_audio.Source.PlaysMusic = false;
			_audio.Pass(220);
			// On the source itself, without a copy’s buffer.
			AssertPulses("source", pulses, pulse, 1, late: 0);
		}
		Assert.IsTrue(_audio["a"].Played.Skip(start).Concat(_audio["b"].Played.Skip(start)).All(s => s == 0), "No copy plays them.");
		_audio.Source.PlaysMusic = true;
		PassUntilHeard("a");
		PassUntilHeard("b");
		_audio.Pass(20);
		AssertDelay("a", Copy, Now - 10 * SimulatedAudio.Period, Now);
		AssertDelay("b", Copy + 100, Now - 10 * SimulatedAudio.Period, Now);
	}

	/// <summary>
	/// Windows turns down the sound of a source without a volume control of its own before it is copied: the pulses on a copy are as
	/// much quieter, so that they are no louder than what it plays otherwise.
	/// </summary>
	[TestMethod]
	public void PulsesAreAsLoudAsTheSourceMakesItsSound()
	{
		(_audio.Source.SoftwareVolume, _audio.Source.Decibels) = (true, -20);
		_audio.Source.PlaysMusic = true;
		var engine = Start(new TargetConfig("a", 0));
		PassUntilHeard("a");
		_audio.Pass(20);
		Assert.AreEqual(Copy * FramesPerMillisecond, _audio.MusicDelay("a", Now - 10 * SimulatedAudio.Period, Now, volume: 0.1));
		var pulse = Pulse.Chirps(1);
		using var pulses = engine.PlayPulses("a", pulse, LagAlignment.CopyMilliseconds);
		_audio.PassUntil(() => pulses.TimeOf(0) is not null, "the pulses to start");
		_audio.Pass(130);
		AssertPulses("a", pulses, pulse, 0.1);
	}

	private int Now => _audio.Source.Played.Count;

	private MirrorEngine Start(params TargetConfig[] targets)
	{
		_engine = new MirrorEngine("source", targets, getDevice: _audio.GetDevice);
		_engine.Start();
		_audio.PassUntil(() => _audio.Source.IsRecorded, "the recording to start");
		return _engine;
	}

	private TargetStatus StatusOf(string id) => _engine!.GetStatus().FirstOrDefault(s => s.DeviceId == id) ?? new TargetStatus();

	/// <summary>Until a whole period of the music plays on the device.</summary>
	private void PassUntilHeard(string id)
	{
		var from = Now;
		_audio.PassUntil(() => _audio[id].Played.Count >= from + SimulatedAudio.Period
			&& _audio[id].Played.Skip(Now - SimulatedAudio.Period).All(s => s != 0), $"{id} to play");
	}

	private void AssertDelay(string id, int milliseconds, int from, int to)
		=> Assert.AreEqual(milliseconds * FramesPerMillisecond, _audio.MusicDelay(id, from, to), $"{id}: its sound is this many frames late.");

	/// <summary>
	/// Every pulse plays in full, with silence around it, when the player says that it is due: to within the millisecond by which a
	/// copy’s buffer is shorter than <see cref="LagAlignment.CopyMilliseconds"/>.
	/// </summary>
	private void AssertPulses(string id, PulsePlayer pulses, Pulse pulse, double volume, int late = Copy - LagAlignment.CopyMilliseconds)
	{
		var played = _audio[id].Played;
		var sound = pulse.CreateSound(SimulatedAudio.SampleRate);
		for (var k = 0; k < pulse.Count; k++)
		{
			var due = (int)SimulatedStream.FrameAt(pulses.TimeOf(k)!.Value) + late * FramesPerMillisecond;
			for (var i = -SimulatedAudio.Period; i < sound.Length + SimulatedAudio.Period; i++)
			{
				var expected = i < 0 || i >= sound.Length ? 0 : sound[i] * volume;
				Assert.AreEqual(expected, played[due + i], 1e-6, $"{id}: pulse {k}, frame {i}.");
			}
		}
	}
}
