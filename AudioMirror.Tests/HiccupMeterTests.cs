using JocysCom.AudioMirror.Network;

namespace JocysCom.AudioMirror.Tests;

/// <summary>The least delay worked out from a listener’s reports, one a second.</summary>
[TestClass]
public class HiccupMeterTests
{
	private static readonly DateTime Start = new(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);

	/// <summary>A meter at the end of its listener’s first seconds, which were as bad as can be and count for nothing.</summary>
	private static HiccupMeter Started(int delay = 0)
	{
		var meter = new HiccupMeter();
		StartPlaying(meter, delay, Start);
		return meter;
	}

	private static void StartPlaying(HiccupMeter meter, int delay, DateTime end)
	{
		meter.Delay = delay;
		for (var i = HiccupMeter.StartReports; i > 0; i--)
			meter.Add(HiccupMeter.MostDelay, end.AddSeconds(-i));
		Assert.AreEqual(0, meter.LeastDelay, "The first seconds count for nothing.");
	}

	/// <summary>One hiccup can spoil two reports: only the third late one asks, for what the longest hiccup needed and a little more.</summary>
	[TestMethod]
	public void AsksForADelayAtTheThirdLateReport()
	{
		var meter = Started();
		meter.Add(130, Start);
		meter.Add(120, Start.AddSeconds(1));
		Assert.AreEqual(0, meter.LeastDelay);
		meter.Add(-60, Start.AddSeconds(2));
		Assert.AreEqual(0, meter.LeastDelay, "A report in time counts for nothing.");
		meter.Add(90, Start.AddSeconds(30));
		Assert.AreEqual(150, meter.LeastDelay);
	}

	[TestMethod]
	public void ForgetsALateReportAfterAMinute()
	{
		var meter = Started();
		for (var i = 0; i < 10; i++)
			meter.Add(130, Start.AddSeconds(31 * i));
		Assert.AreEqual(0, meter.LeastDelay, "Never more than two within a minute.");
	}

	/// <summary>The listener’s own delay rides some hiccups out; a new one starts the search afresh, for what it does not.</summary>
	[TestMethod]
	public void AsksOnlyForMoreThanTheListenersDelay()
	{
		var meter = Started(delay: 150);
		for (var i = 0; i < 5; i++)
			meter.Add(150, Start.AddSeconds(i));
		Assert.AreEqual(0, meter.LeastDelay, "Its delay was just enough.");
		for (var i = 5; i < 8; i++)
			meter.Add(220, Start.AddSeconds(i));
		Assert.AreEqual(250, meter.LeastDelay);
		StartPlaying(meter, 250, Start.AddSeconds(20));
		for (var i = 20; i < 23; i++)
			meter.Add(310, Start.AddSeconds(i));
		Assert.AreEqual(350, meter.LeastDelay);
	}

	/// <summary>No delay asked for helps where the network stands still for longer, or sends nothing.</summary>
	[TestMethod]
	[DataRow(HiccupMeter.MostDelay, HiccupMeter.MostDelay)]
	[DataRow(HiccupMeter.MostDelay + 1, 0)]
	[DataRow(HiccupMeter.NothingCame, 0)]
	public void AsksForNoMoreThanTheMost(int needed, int asked)
	{
		var meter = Started();
		for (var i = 0; i < 3; i++)
			meter.Add(needed, Start.AddSeconds(i));
		Assert.AreEqual(asked, meter.LeastDelay);
	}

	/// <summary>After ten minutes of sound it says which delay would have done, so a listener keeps none it no longer needs.</summary>
	[TestMethod]
	[DataRow(-70, 0)]
	[DataRow(0, 0)]
	[DataRow(130, 150)]
	public void SaysWhatWouldHaveDoneAfterTenMinutes(int longest, int calm)
	{
		var meter = Started(delay: 300);
		meter.Add(longest, Start);
		for (var i = 1; i < 600; i++)
		{
			Assert.IsNull(meter.CalmDelay, "Too early to tell.");
			meter.Add(-75, Start.AddSeconds(i));
		}
		Assert.AreEqual(calm, meter.CalmDelay);
	}
}
