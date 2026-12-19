using System.Text.RegularExpressions;

namespace JocysCom.AudioMirror.Tests;

[TestClass]
public class LagAlignmentTests
{
	[TestMethod]
	public void LinesTheCopiesUpWithThePicture()
	{
		var source = new DeviceItem("source", "Speakers", DeviceStatus.Source, 0);
		var headphones = new DeviceItem("bluetooth", "Headphones (Earbuds)", DeviceStatus.Enabled, 30) { LagMilliseconds = 200 };
		var dongle = new DeviceItem("dongle", "Headset Earphone (BT Dongle)", DeviceStatus.Enabled, 0) { LagMilliseconds = 40 };
		var items = new[] { source, headphones, dongle };
		Assert.AreEqual(-225, LagAlignment.ShortestPlayerDelay(items, source), "Players wait for the slowest: 25 ms of buffer and 200 ms of lag.");
		var delays = LagAlignment.Align(items, -225).ToDictionary(d => d.Item, d => d.Delay);
		Assert.AreEqual(2, delays.Count, "Only the copies get a delay: nothing can delay the source.");
		Assert.AreEqual(0, delays[headphones], "The slowest copy needs none.");
		Assert.AreEqual(160, delays[dongle], "225 - 25 - 40 ms.");
		Align(items, -2000);
		Assert.AreEqual(1775, headphones.DelayMilliseconds, "With a longer audio delay, every copy waits longer.");
		Assert.AreEqual(1935, dongle.DelayMilliseconds);
		Assert.AreEqual(0, LagAlignment.Sync(headphones, -2000));
		Assert.AreEqual(0, LagAlignment.Sync(dongle, -2000));
	}

	/// <summary>Headphones made the source play later than a copy can: the players wait for them, and so does the copy.</summary>
	[TestMethod]
	public void WaitsForASlowerSource()
	{
		var source = new DeviceItem("source", "Headphones (Earbuds)", DeviceStatus.Source, 0) { LagMilliseconds = 300 };
		var dongle = new DeviceItem("dongle", "Headset Earphone (BT Dongle)", DeviceStatus.Enabled, 0) { LagMilliseconds = 40 };
		var items = new[] { source, dongle };
		Assert.AreEqual(-300, LagAlignment.ShortestPlayerDelay(items, source));
		Assert.AreEqual(235, LagAlignment.Align(items, -300).Single().Delay, "300 - 25 - 40 ms.");
	}

	/// <summary>A listener’s lag counts from when the PC sends the sound, with no copy’s buffer: a slow listener sets the pace.</summary>
	[TestMethod]
	public void LinesTheListenersUpWithTheDevices()
	{
		var source = new DeviceItem("source", "Speakers", DeviceStatus.Source, 0) { LagMilliseconds = 20 };
		var headphones = new DeviceItem("bluetooth", "Headphones (Earbuds)", DeviceStatus.Enabled, 0) { LagMilliseconds = 200 };
		var listener = new DeviceItem("listener:1", "Android (Chrome)", DeviceStatus.Enabled, 0, isListener: true) { LagMilliseconds = 350 };
		var items = new[] { source, headphones, listener };
		Assert.AreEqual(-350, LagAlignment.ShortestPlayerDelay(items, source));
		var delays = LagAlignment.Align(items, -350).ToDictionary(d => d.Item, d => d.Delay);
		Assert.AreEqual(0, delays[listener], "The slowest needs none.");
		Assert.AreEqual(125, delays[headphones], "350 - 25 - 200 ms.");
		listener.LagMilliseconds = 100;
		Assert.AreEqual(-225, LagAlignment.ShortestPlayerDelay(items, source), "The headphones are the slowest now.");
		delays = LagAlignment.Align(items, -225).ToDictionary(d => d.Item, d => d.Delay);
		Assert.AreEqual(125, delays[listener], "225 - 100 ms: the copy’s buffer is not on its way.");
		CollectionAssert.AreEqual(new[] { DeviceStatus.Enabled, DeviceStatus.Disabled }, listener.Choices.ToArray(), "A listener cannot be the source.");
	}

	/// <summary>A listener whose network holds its sound up keeps a delay of its own, though it is the slowest: the players wait for it too.</summary>
	[TestMethod]
	public void WaitsForAListenersLeastDelay()
	{
		var source = new DeviceItem("source", "Speakers", DeviceStatus.Source, 0) { LagMilliseconds = 20 };
		var headphones = new DeviceItem("bluetooth", "Headphones (Earbuds)", DeviceStatus.Enabled, 0) { LagMilliseconds = 200 };
		var listener = new DeviceItem("listener:1", "Android (Chrome)", DeviceStatus.Enabled, 0, isListener: true)
		{
			LagMilliseconds = 1150,
			LeastDelayMilliseconds = 250,
		};
		var items = new[] { source, headphones, listener };
		Assert.AreEqual(-1400, LagAlignment.ShortestPlayerDelay(items, source));
		Assert.AreEqual(-1400, LagAlignment.ShortestPlayerDelay(items, headphones), "The listener is the slowest whichever device is the source.");
		Align(items, -1400);
		Assert.AreEqual(250, listener.DelayMilliseconds, "The slowest, and still a delay to ride out hiccups with.");
		Assert.AreEqual(1175, headphones.DelayMilliseconds, "1400 - 25 - 200 ms.");
		Align(items, -1200);
		Assert.AreEqual(250, listener.DelayMilliseconds, "It keeps that delay when the players wait too little for it.");
		Assert.AreEqual(200, LagAlignment.Sync(listener, -1200), "So it is heard late: 1150 + 250 - 1200 ms.");
		listener.LagMilliseconds = 50;
		listener.LeastDelayMilliseconds = 100;
		Assert.AreEqual(175, LagAlignment.Align(items, -225).Single(d => d.Item == listener).Delay,
			"Waiting for the picture, 225 - 50 ms, is more than it needs: nothing comes on top.");
	}

	/// <summary>
	/// The lag window plays its chirps as the source’s sound is played, and counts each lag from when the device or listener is due
	/// to play them: the same reckoning as the alignment’s, so all are heard together. The user’s own numbers.
	/// </summary>
	[TestMethod]
	public void CountsALagFromWhenTheDeviceIsDueToPlay()
	{
		var source = new DeviceItem("source", "Headphones (USB Adapter)", DeviceStatus.Silent, 289) { LagMilliseconds = 0 };
		var headphones = new DeviceItem("buds", "Headphones (Bluetooth Earbuds 2)", DeviceStatus.Enabled, 446) { LagMilliseconds = 137 };
		var listener = new DeviceItem("listener:1", "Android (Chrome)", DeviceStatus.Enabled, 150, isListener: true) { LagMilliseconds = 458 };
		Assert.AreEqual(0, LagAlignment.PlaysAfter(source), "The delay it had as a copy delays no source.");
		Assert.AreEqual(471, LagAlignment.PlaysAfter(headphones), "25 ms of buffer and 446 ms of delay.");
		Assert.AreEqual(150, LagAlignment.PlaysAfter(listener));
		Assert.AreEqual(608, LagAlignment.HeardAfter(headphones));
		Assert.AreEqual(608, LagAlignment.HeardAfter(listener));
		listener.LagMilliseconds = null;
		Assert.IsNull(LagAlignment.HeardAfter(listener), "Without a lag it is not known.");
	}

	/// <summary>A listener that is away plays nothing, Enabled or not, and leaves the players as they are.</summary>
	[TestMethod]
	public void LeavesDevicesThatAreNotMeasuredOrNotPlaying()
	{
		var source = new DeviceItem("source", "Speakers", DeviceStatus.Source, 0);
		var notMeasured = new DeviceItem("a", "Speakers (USB Transmitter)", DeviceStatus.Enabled, 15);
		var disabled = new DeviceItem("b", "Headphones (Earbuds)", DeviceStatus.Disabled, 0) { LagMilliseconds = 200 };
		var away = new DeviceItem("listener:1", "Android (Chrome)", DeviceStatus.Enabled, 0, isListener: true, isAway: true)
		{
			LagMilliseconds = 450,
		};
		var items = new[] { source, notMeasured, disabled, away };
		Assert.IsFalse(LagAlignment.IsPlaying(away));
		Assert.IsNull(LagAlignment.Sync(away, -500));
		Assert.AreEqual(0, LagAlignment.Align(items, -500).Count);
		Assert.IsNull(LagAlignment.ShortestPlayerDelay(items, source), "No playing device has a measured lag.");
		Assert.IsNull(LagAlignment.Plan(items, -500));
		Assert.AreSame(source, LagAlignment.RecommendedSource(items), "Nothing says that another would be better.");
		source.LagMilliseconds = 20;
		Assert.AreEqual(-20, LagAlignment.ShortestPlayerDelay(items, source), "Nothing waits for the away listener.");
		Assert.AreEqual(PlayerFit.OutOfSync, LagAlignment.Check(items, -20), "The device not measured.");
		notMeasured.Status = DeviceStatus.Disabled;
		Assert.AreEqual(PlayerFit.InSync, LagAlignment.Check(items, -20));
		var back = new DeviceItem(away.DeviceId, away.Name, DeviceStatus.Enabled, 0, isListener: true) { LagMilliseconds = 450 };
		Assert.AreEqual(-450, LagAlignment.ShortestPlayerDelay(new[] { source, back }, source), "Back, it is waited for.");
	}

	/// <summary>
	/// Each delay is reckoned from the players’ audio delay alone: whichever devices and listeners come or go, the others keep
	/// theirs, so nothing is heard on them.
	/// </summary>
	[TestMethod]
	public void ADeviceThatComesOrGoesChangesNoOtherDelay()
	{
		var random = new Random(1);
		for (var round = 0; round < 1000; round++)
		{
			var items = RandomItems(random, DeviceStatus.Source);
			var playerDelay = -random.Next(2001);
			var all = LagAlignment.Align(items, playerDelay).ToDictionary(d => d.Item, d => d.Delay);
			var some = items.Where(i => i.IsSource || random.Next(2) == 0).ToList();
			foreach (var (item, delay) in LagAlignment.Align(some, playerDelay))
				Assert.AreEqual(all[item], delay, $"Round {round}: {item.Name}.");
		}
	}

	/// <summary>
	/// Headphones and a phone, with both players at -598 ms: in sync with both; with the headphones alone, longer than needed, and
	/// still in sync. A player whose picture waits too little, or a device never measured, is out of sync.
	/// </summary>
	[TestMethod]
	public void ShowsHowAPlayerGoesWithTheDevices()
	{
		var source = new DeviceItem("source", "Headphones (USB Adapter)", DeviceStatus.Silent, 0) { LagMilliseconds = 0 };
		var headphones = new DeviceItem("buds", "Headphones (Bluetooth Earbuds 2)", DeviceStatus.Enabled, 0) { LagMilliseconds = 352 };
		var phone = new DeviceItem("listener:1", "Android (Chrome)", DeviceStatus.Enabled, 0, isListener: true)
		{
			LagMilliseconds = 448,
			LeastDelayMilliseconds = 150,
		};
		var items = new[] { source, headphones, phone };
		Align(items, -598);
		Assert.AreEqual((221, 150), (headphones.DelayMilliseconds, phone.DelayMilliseconds));
		Assert.AreEqual(PlayerFit.InSync, LagAlignment.Check(items, -598));
		Assert.AreEqual(PlayerFit.Longer, LagAlignment.Check(new[] { source, headphones }, -598), "The headphones need 377 ms.");
		Assert.AreEqual(PlayerFit.InSync, LagAlignment.Check(items, -473), "125 ms late: most people do not notice.");
		Assert.AreEqual(PlayerFit.OutOfSync, LagAlignment.Check(items, -472));
		Assert.AreEqual(PlayerFit.OutOfSync, LagAlignment.Check(items, 0), "A player that was never set.");
		Assert.AreEqual(PlayerFit.OutOfSync, LagAlignment.Check(items, -2000), "The player waits, and the devices do not.");
		Align(items, -643);
		Assert.AreEqual(PlayerFit.InSync, LagAlignment.Check(items, -643), "45 ms more than needed is too little to speak of.");
		Align(items, -644);
		Assert.AreEqual(PlayerFit.Longer, LagAlignment.Check(items, -644));
		phone.LagMilliseconds = null;
		Assert.AreEqual(PlayerFit.OutOfSync, LagAlignment.Check(items, -644), "Nobody knows when the phone is heard.");
		Assert.AreEqual(PlayerFit.Unknown, LagAlignment.Check(new[] { source }, -598), "Nobody hears anything.");
	}

	/// <summary>A device slower than the players wait for is heard late, and the others stay in sync: only its own mark is red.</summary>
	[TestMethod]
	public void ASlowerDeviceIsLateAlone()
	{
		var source = new DeviceItem("source", "Headphones (USB Adapter)", DeviceStatus.Silent, 0);
		var headphones = new DeviceItem("buds", "Headphones (Earbuds)", DeviceStatus.Enabled, 0) { LagMilliseconds = 352 };
		var slow = new DeviceItem("old", "Headphones (Old)", DeviceStatus.Enabled, 0) { LagMilliseconds = 700 };
		var items = new[] { source, headphones, slow };
		Align(items, -598);
		Assert.AreEqual(0, slow.DelayMilliseconds);
		Assert.AreEqual(127, LagAlignment.Sync(slow, -598), "25 + 700 - 598 ms.");
		Assert.IsTrue(LagAlignment.IsNoticeable(127));
		Assert.AreEqual(0, LagAlignment.Sync(headphones, -598));
		Assert.AreEqual((source, -725), LagAlignment.Plan(items, -598), "The players have to wait for it.");
	}

	/// <summary>
	/// A source faster than a copy is heard before the picture: nothing can make it play later. The slowest device, as the source,
	/// puts every device in time with the picture.
	/// </summary>
	[TestMethod]
	public void ShowsAFasterSourceHeardBeforeThePicture()
	{
		var buds = new DeviceItem("buds", "Headphones (Bluetooth Earbuds 2)", DeviceStatus.Source, 0) { LagMilliseconds = 144 };
		var transmitter = new DeviceItem("transmitter", "Speakers (BT Transmitter)", DeviceStatus.Enabled, 0) { LagMilliseconds = 289 };
		var adapter = new DeviceItem("adapter", "Headphones (USB Adapter)", DeviceStatus.Enabled, 0) { LagMilliseconds = 0 };
		var realtek = new DeviceItem("realtek", "Speakers (Realtek(R) Audio)", DeviceStatus.Disabled, 146) { LagMilliseconds = 143 };
		var items = new[] { buds, transmitter, adapter, realtek };
		Assert.AreEqual(-314, LagAlignment.ShortestPlayerDelay(items, buds), "25 ms of buffer and 289 ms of lag.");
		Align(items, -314);
		Assert.AreEqual(-170, LagAlignment.Sync(buds, -314), "The source is heard 144 ms after the source’s clock: 314 - 144 ms early.");
		Assert.AreEqual(0, LagAlignment.Sync(transmitter, -314));
		Assert.AreEqual(0, LagAlignment.Sync(adapter, -314), "25 + 289 + 0 - 314 ms.");
		Assert.IsNull(LagAlignment.Sync(realtek, -314), "A disabled device plays nothing.");
		Assert.AreEqual(PlayerFit.OutOfSync, LagAlignment.Check(items, -314));
		Assert.AreSame(transmitter, LagAlignment.RecommendedSource(items), "The slowest playing device.");
		Assert.AreEqual(-289, LagAlignment.ShortestPlayerDelay(items, transmitter), "The transmitter as the source has no copy’s buffer to wait for.");
		Assert.AreEqual((transmitter, -314), LagAlignment.Plan(items, -314), "25 ms more than it needs: the players stay as they are.");
		Assert.AreEqual((transmitter, -289), LagAlignment.Plan(items, -144), "Players set for the earbuds alone have to wait longer.");
		var switched = Switch(items, transmitter);
		Align(switched, -289);
		Assert.AreEqual(120, switched[0].DelayMilliseconds, "289 - 25 - 144 ms.");
		Assert.AreEqual(264, switched[2].DelayMilliseconds, "289 - 25 - 0 ms.");
		Assert.AreEqual(PlayerFit.InSync, LagAlignment.Check(switched, -289));
		Assert.IsTrue(switched.All(i => LagAlignment.Sync(i, -289) is null or 0), "Every playing device in time with the picture.");
	}

	/// <summary>Only a playing device with a measured lag takes the source’s place: a listener cannot be the source.</summary>
	[TestMethod]
	public void RecommendsOnlyAPlayingDeviceWithALag()
	{
		var source = new DeviceItem("source", "Speakers", DeviceStatus.Source, 0) { LagMilliseconds = 20 };
		var disabled = new DeviceItem("a", "Headphones (Earbuds)", DeviceStatus.Disabled, 0) { LagMilliseconds = 400 };
		var notMeasured = new DeviceItem("b", "Speakers (USB Transmitter)", DeviceStatus.Enabled, 0);
		var listener = new DeviceItem("listener:1", "Android (Chrome)", DeviceStatus.Enabled, 0, isListener: true) { LagMilliseconds = 350 };
		var items = new[] { source, disabled, notMeasured, listener };
		Assert.AreSame(source, LagAlignment.RecommendedSource(items));
		Assert.AreEqual((source, -350), LagAlignment.Plan(items, null), "The listener is the slowest that plays.");
		source.LagMilliseconds = null;
		var copy = new DeviceItem("c", "Headphones (BT Transmitter)", DeviceStatus.Enabled, 0) { LagMilliseconds = 200 };
		Assert.AreSame(source, LagAlignment.RecommendedSource(new[] { source, copy }),
			"The source was never measured: it may be as slow. It is measured first.");
	}

	/// <summary>A source as slow as the others, or nearly, stays: changing it interrupts everyone for nothing.</summary>
	[TestMethod]
	public void KeepsASourceSlowEnough()
	{
		var copy = new DeviceItem("copy", "Headphones (BT Transmitter)", DeviceStatus.Enabled, 0) { LagMilliseconds = 200 };
		var source = new DeviceItem("source", "Headphones (Earbuds)", DeviceStatus.Source, 0) { LagMilliseconds = 200 };
		var items = new[] { copy, source };
		Assert.AreSame(source, LagAlignment.RecommendedSource(items));
		source.LagMilliseconds = 180;
		Assert.AreSame(source, LagAlignment.RecommendedSource(items), "Heard 45 ms before the copy, 25 + 200 - 180: nobody notices.");
		source.LagMilliseconds = 179;
		Assert.AreSame(copy, LagAlignment.RecommendedSource(items));
	}

	/// <summary>
	/// CONFIGURE changes only what is out of sync. With a source nobody hears, a longer audio delay than needed stays, and so a
	/// slower device fits in without a change; a source that is heard cannot wait for it.
	/// </summary>
	[TestMethod]
	public void KeepsADelayThatSuitsEveryDevice()
	{
		var silent = new DeviceItem("source", "Headphones (USB Adapter)", DeviceStatus.Silent, 0) { LagMilliseconds = 0 };
		var headphones = new DeviceItem("buds", "Headphones (Earbuds)", DeviceStatus.Enabled, 0) { LagMilliseconds = 352 };
		var items = new[] { silent, headphones };
		Assert.AreEqual((silent, -377), LagAlignment.Plan(items, null), "None yet: the least that the headphones need.");
		Assert.AreEqual((silent, -377), LagAlignment.Plan(items, -100), "Too little for them.");
		Assert.AreEqual((silent, -332), LagAlignment.Plan(items, -332), "Heard 45 ms late: close enough to stay.");
		Assert.AreEqual((silent, -377), LagAlignment.Plan(items, -331));
		Assert.AreEqual((silent, -2000), LagAlignment.Plan(items, -2000), "Longer than needed, it stays.");
		var slow = new DeviceItem("listener:1", "Android (Chrome)", DeviceStatus.Enabled, 0, isListener: true) { LagMilliseconds = 1900 };
		Assert.AreEqual((silent, -2000), LagAlignment.Plan(new[] { silent, headphones, slow }, -2000), "A slow phone fits in.");
		var heard = new DeviceItem("source", "Headphones (BT Transmitter)", DeviceStatus.Source, 0) { LagMilliseconds = 352 };
		Assert.AreEqual((heard, -377), LagAlignment.Plan(new[] { heard, headphones }, -2000), "Heard 1648 ms before the picture.");
	}

	/// <summary>
	/// Asked for the shortest, as by CONFIGURE while the delay goes with the largest lag, a longer delay gives way too. Not for
	/// 45 ms or less: that is too little to close a player for.
	/// </summary>
	[TestMethod]
	public void GivesUpALongerDelayForTheShortest()
	{
		var silent = new DeviceItem("source", "Headphones (USB Adapter)", DeviceStatus.Silent, 0) { LagMilliseconds = 0 };
		var headphones = new DeviceItem("buds", "Headphones (Earbuds)", DeviceStatus.Enabled, 0) { LagMilliseconds = 352 };
		var items = new[] { silent, headphones };
		Assert.AreEqual((silent, -377), LagAlignment.Plan(items, -2000, shortest: true));
		Assert.AreEqual((silent, -377), LagAlignment.Plan(items, -423, shortest: true));
		Assert.AreEqual((silent, -422), LagAlignment.Plan(items, -422, shortest: true), "45 ms more than needed.");
		Assert.AreEqual((silent, -332), LagAlignment.Plan(items, -332, shortest: true), "45 ms less, and in sync: it stays too.");
		Assert.AreEqual((silent, -2000), LagAlignment.Plan(items, -2000, isFixed: true, shortest: true), "A fixed one is the user’s.");
		Assert.IsNull(LagAlignment.Plan(new[] { silent }, -2000, shortest: true), "Nobody hears anything: there is no shortest.");
	}

	/// <summary>
	/// A fixed audio delay stays, whatever it leaves out of sync: a source that is heard is early with a long one, and a device
	/// too slow for a short one is late. The others are lined up with it all the same.
	/// </summary>
	[TestMethod]
	public void KeepsAFixedDelay()
	{
		var source = new DeviceItem("source", "Headphones (USB Adapter)", DeviceStatus.Source, 0) { LagMilliseconds = 40 };
		var headphones = new DeviceItem("buds", "Headphones (Earbuds)", DeviceStatus.Enabled, 0) { LagMilliseconds = 352 };
		var items = new[] { source, headphones };
		Assert.AreEqual((headphones, -352), LagAlignment.Plan(items, -2000), "Not fixed, it gives way to one that suits both.");
		Assert.AreEqual((source, -2000), LagAlignment.Plan(items, -2000, isFixed: true), "The headphones as the source would be early too.");
		Align(items, -2000);
		Assert.AreEqual(-1960, LagAlignment.Sync(source, -2000));
		Assert.AreEqual(0, LagAlignment.Sync(headphones, -2000));
		Assert.AreEqual(PlayerFit.OutOfSync, LagAlignment.Check(items, -2000));
		var silent = new DeviceItem("source", "Headphones (USB Adapter)", DeviceStatus.Silent, 0) { LagMilliseconds = 40 };
		items = new[] { silent, headphones };
		Assert.AreEqual((silent, -200), LagAlignment.Plan(items, -200, isFixed: true));
		Align(items, -200);
		Assert.AreEqual((0, 177), (headphones.DelayMilliseconds, LagAlignment.Sync(headphones, -200)), "As near as they can get: 25 + 352 - 200 ms.");
		var phone = new DeviceItem("listener:1", "Android (Chrome)", DeviceStatus.Enabled, 0, isListener: true) { LagMilliseconds = 448 };
		Assert.AreEqual((null, -2000), LagAlignment.Plan(new[] { phone }, -2000, isFixed: true), "Listeners alone have no source.");
		Assert.AreEqual((silent, -377), LagAlignment.Plan(items, null, isFixed: true), "None yet: the first one found is the one that stays.");
		headphones.LagMilliseconds = null;
		Assert.AreEqual((silent, -2000), LagAlignment.Plan(items, -2000, isFixed: true), "The players can have it before anything is measured.");
	}

	/// <summary>With a fixed audio delay, another device is made the source only when that leaves fewer devices out of sync.</summary>
	[TestMethod]
	public void AFixedDelayMayNeedAnotherSource()
	{
		var fast = new DeviceItem("fast", "Headphones (USB Adapter)", DeviceStatus.Source, 0) { LagMilliseconds = 40 };
		var middle = new DeviceItem("middle", "Headphones (Earbuds)", DeviceStatus.Enabled, 0) { LagMilliseconds = 352 };
		var slow = new DeviceItem("slow", "Headphones (Old)", DeviceStatus.Enabled, 0) { LagMilliseconds = 700 };
		Assert.AreEqual((middle, -352), LagAlignment.Plan(new[] { fast, middle }, -352, isFixed: true), "Then both are in sync.");
		Assert.AreEqual((middle, -300), LagAlignment.Plan(new[] { fast, middle }, -300, isFixed: true), "52 ms late: nobody notices.");
		Assert.AreEqual((slow, -300), LagAlignment.Plan(new[] { fast, slow }, -300, isFixed: true), "Late as a copy too, and the fast one can wait.");
		Assert.AreEqual((middle, -300), LagAlignment.Plan(new[] { fast, middle, slow }, -300, isFixed: true),
			"The slow one is late either way: the source is one that the delay suits.");
		var source = new DeviceItem("middle", "Headphones (Earbuds)", DeviceStatus.Source, 0) { LagMilliseconds = 352 };
		Assert.AreEqual((source, -300), LagAlignment.Plan(new[] { source, slow }, -300, isFixed: true), "The slow one as the source would be late too.");
		// 25 ms of buffer make the difference: late as a copy, and not as the source.
		var copy = new DeviceItem("copy", "Headphones (BT Transmitter)", DeviceStatus.Enabled, 0) { LagMilliseconds = 410 };
		Assert.AreEqual((copy, -300), LagAlignment.Plan(new[] { source, copy }, -300, isFixed: true));
		source.Status = DeviceStatus.Silent;
		Assert.AreEqual((source, -300), LagAlignment.Plan(new[] { source, copy }, -300, isFixed: true), "A source nobody hears stays.");
		source.Status = DeviceStatus.Source;
		source.LagMilliseconds = null;
		Assert.AreEqual((source, -300), LagAlignment.Plan(new[] { source, copy }, -300, isFixed: true), "One that was never measured stays too.");
	}

	/// <summary>
	/// Whatever the lags and a fixed audio delay: the delay stays, the source changes only to leave fewer out of sync, and no other
	/// source would leave fewer still.
	/// </summary>
	[TestMethod]
	[DataRow(DeviceStatus.Source)]
	[DataRow(DeviceStatus.Silent)]
	public void ThePlanLeavesTheFewestRedWithAFixedDelay(DeviceStatus sourceStatus)
	{
		var random = new Random(1);
		var (stayed, changed) = (0, 0);
		for (var round = 0; round < 5000; round++)
		{
			var items = RandomItems(random, sourceStatus);
			var playerDelay = -random.Next(1, 1501);
			var plan = LagAlignment.Plan(items, playerDelay, isFixed: true)!.Value;
			Assert.AreEqual(playerDelay, plan.PlayerDelay, $"Round {round}: the delay is fixed.");
			var replaceable = sourceStatus == DeviceStatus.Source && items[0].LagMilliseconds is not null;
			var fewest = Red(plan.Source!);
			if (plan.Source == items[0])
			{
				stayed++;
			}
			else
			{
				changed++;
				Assert.IsTrue(replaceable, $"Round {round}: a source that is silent or has no lag stays.");
				Assert.IsTrue(fewest < Red(items[0]), $"Round {round}: the source changed for nothing.");
			}
			if (replaceable)
				foreach (var other in items.Where(i => !i.IsListener && i.Status == DeviceStatus.Enabled && i.LagMilliseconds is not null))
					Assert.IsTrue(Red(other) >= fewest, $"Round {round}: {other.Name} would be a better source.");

			int Red(DeviceItem source)
			{
				var after = Switch(items, source);
				Align(after, playerDelay);
				return after.Count(i => LagAlignment.Sync(i, playerDelay) is { } sync && LagAlignment.IsNoticeable(sync));
			}
		}
		Assert.IsTrue(stayed > 100, $"{stayed} stayed: the rounds try too little.");
		Assert.AreEqual(sourceStatus == DeviceStatus.Source, changed > 100, $"{changed} changed.");
	}

	/// <summary>
	/// What Auto configure does, and CONFIGURE: whatever the lags and the audio delay in use, the plan puts every playing device and
	/// listener in time with the picture, and changes neither the source nor the audio delay while they do. Asked for the shortest,
	/// it keeps no delay longer than needed. Only a listener slower than every device can leave the source early: a listener cannot
	/// be the source.
	/// </summary>
	[TestMethod]
	[DataRow(DeviceStatus.Source, false)]
	[DataRow(DeviceStatus.Silent, false)]
	[DataRow(DeviceStatus.Source, true)]
	[DataRow(DeviceStatus.Silent, true)]
	public void ThePlanLeavesNothingRed(DeviceStatus sourceStatus, bool shortest)
	{
		var random = new Random(1);
		var (kept, changed, early, shortened) = (0, 0, 0, 0);
		for (var round = 0; round < 5000; round++)
		{
			var items = RandomItems(random, sourceStatus);
			var playerDelay = -random.Next(1501);
			Align(items, playerDelay);
			var suits = LagAlignment.Suits(items, items[0], playerDelay, playerDelay);
			if (LagAlignment.Plan(items, playerDelay, shortest: shortest) is not { } plan)
			{
				Assert.IsTrue(items.All(i => !LagAlignment.IsPlaying(i) || i.LagMilliseconds is null), $"Round {round}: no plan.");
				continue;
			}
			var longer = playerDelay < LagAlignment.ShortestPlayerDelay(items, items[0]) - LagAlignment.NoticeableEarlyMilliseconds;
			if (suits && shortest && longer)
			{
				shortened++;
				Assert.AreEqual((items[0], LagAlignment.ShortestPlayerDelay(items, items[0])!.Value), plan, $"Round {round}: the least they need.");
			}
			else if (suits)
			{
				kept++;
				Assert.AreEqual((items[0], playerDelay), plan, $"Round {round}: everything was in sync already.");
			}
			else
			{
				changed++;
				Assert.AreNotEqual((items[0], playerDelay), plan, $"Round {round}: something was out of sync.");
			}
			Assert.IsTrue(!shortest || plan.PlayerDelay >= LagAlignment.ShortestPlayerDelay(items, plan.Source) - LagAlignment.NoticeableEarlyMilliseconds,
				$"Round {round}: {plan.PlayerDelay} ms is longer than needed.");
			Assert.IsTrue(sourceStatus == DeviceStatus.Source || plan.Source == items[0], $"Round {round}: a silent source stays.");
			Assert.IsFalse(plan.Source!.IsListener, $"Round {round}: a listener cannot be the source.");
			var after = Switch(items, plan.Source);
			Align(after, plan.PlayerDelay);
			foreach (var item in after)
			{
				if (LagAlignment.Sync(item, plan.PlayerDelay) is not { } sync || Math.Abs(sync) <= LagAlignment.NoticeableEarlyMilliseconds)
					continue;
				early++;
				var slowerListener = after.Any(l => l.IsListener && l.Status == DeviceStatus.Enabled
					&& l.LagMilliseconds + l.LeastDelayMilliseconds - item.LagMilliseconds > LagAlignment.NoticeableEarlyMilliseconds);
				Assert.IsTrue(item.Status == DeviceStatus.Source && sync < 0 && slowerListener,
					$"Round {round}: {item.Name} is heard {sync} ms after the picture.");
			}
		}
		Assert.IsTrue(kept > 100 && changed > 100, $"{kept} kept and {changed} changed: the rounds try too little.");
		Assert.AreEqual(shortest, shortened > 100, $"{shortened} shortened.");
		Assert.AreEqual(sourceStatus == DeviceStatus.Source, early > 0, "A silent source is heard by nobody, so nothing is early.");
	}

	/// <summary>
	/// Nobody hears a silent source, so its lag does not count: the devices heard are lined up with the slowest of them, and the
	/// source stays. For example: a device with 400 ms of lag, silent or heard, and a copy with 200 ms.
	/// </summary>
	[TestMethod]
	public void LinesUpOnlyTheDevicesHeardWhileTheSourceIsSilent()
	{
		var silent = new DeviceItem("slow", "Device 1", DeviceStatus.Silent, 0) { LagMilliseconds = 400 };
		var copy = new DeviceItem("fast", "Device 2", DeviceStatus.Enabled, 0) { LagMilliseconds = 200 };
		var items = new[] { silent, copy };
		Assert.AreEqual(-225, LagAlignment.ShortestPlayerDelay(items, silent),
			"25 ms of buffer and 200 ms of lag; the silent source’s 400 ms do not count.");
		Assert.AreEqual(0, LagAlignment.Align(items, -225).Single().Delay, "The copy is the slowest device heard.");
		Assert.AreEqual(0, LagAlignment.Sync(copy, -225));
		Assert.IsNull(LagAlignment.Sync(silent, -225), "Nobody hears it, so it shows no Sync.");
		Assert.AreSame(silent, LagAlignment.RecommendedSource(items), "A silent source stays.");
		// Heard, the same device is the slowest: the copy waits for it, and so do the players.
		var heard = new DeviceItem("slow", "Device 1", DeviceStatus.Source, 0) { LagMilliseconds = 400 };
		Assert.AreEqual((heard, -400), LagAlignment.Plan(new[] { heard, copy }, null));
		Assert.AreEqual(175, LagAlignment.Align(new[] { heard, copy }, -400).Single().Delay, "400 - 25 - 200 ms.");
	}

	/// <summary>Muting a device, the source too, changes only what it is heard at: never what is lined up.</summary>
	[TestMethod]
	public void MutingChangesNothingInTheLineUp()
	{
		var source = new DeviceItem("source", "Speakers", DeviceStatus.Source, 0) { LagMilliseconds = 300, Muted = true };
		var copy = new DeviceItem("copy", "Headphones (Earbuds)", DeviceStatus.Enabled, 0) { LagMilliseconds = 100, Muted = true };
		var items = new[] { source, copy };
		Assert.AreEqual((source, -300), LagAlignment.Plan(items, null), "The copy still waits for the muted source.");
		Assert.AreEqual(175, LagAlignment.Align(items, -300).Single().Delay, "300 - 25 - 100 ms.");
	}

	/// <summary>
	/// The drop-down goes on with the sentence that “Auto configure” beside it starts. Its selected index says whether the delay is
	/// fixed: the second choice.
	/// </summary>
	[TestMethod]
	public void TheDropDownSaysWhatTheDelayIsBasedOn()
	{
		var markup = TestApp.WindowMarkup;
		var at = markup.IndexOf("x:Name=\"DelayBasisBox\"");
		var box = markup.Substring(at, markup.IndexOf("</ComboBox>", at) - at);
		var choices = Regex.Matches(box, "<ComboBoxItem Content=\"([^\"]*)\"").Cast<Match>().Select(m => m.Groups[1].Value).ToArray();
		CollectionAssert.AreEqual(new[] { "based on the largest lag", "based on a fixed delay" }, choices);
	}

	/// <summary>ITU-R BT.1359: most people notice sound more than 45 ms before the picture, or more than 125 ms after it.</summary>
	[TestMethod]
	public void NoticesSoundTooFarFromThePicture()
	{
		Assert.IsFalse(LagAlignment.IsNoticeable(-45));
		Assert.IsTrue(LagAlignment.IsNoticeable(-46));
		Assert.IsFalse(LagAlignment.IsNoticeable(125));
		Assert.IsTrue(LagAlignment.IsNoticeable(126));
	}

	/// <summary>Gives the copies and listeners the delays that go with this audio delay, as the window does.</summary>
	private static void Align(IEnumerable<DeviceItem> items, int playerDelay)
	{
		foreach (var (item, delay) in LagAlignment.Align(items, playerDelay))
			item.DelayMilliseconds = delay;
	}

	/// <summary>The rows once this device is the source: the old source takes the status that the new one had.</summary>
	private static List<DeviceItem> Switch(IReadOnlyList<DeviceItem> items, DeviceItem? source)
		=> source is null or { IsSource: true } ? items.ToList()
			: items.Select(i => new DeviceItem(i.DeviceId, i.Name,
				i == source ? DeviceStatus.Source : i.IsSource ? source.Status : i.Status, i.DelayMilliseconds, i.IsListener)
			{
				LagMilliseconds = i.LagMilliseconds,
				LeastDelayMilliseconds = i.LeastDelayMilliseconds,
			}).ToList();

	/// <summary>A source, then up to five devices and listeners: some disabled, some never measured.</summary>
	private static List<DeviceItem> RandomItems(Random random, DeviceStatus sourceStatus)
		=> Enumerable.Range(0, random.Next(1, 7)).Select(i =>
		{
			var isListener = i > 0 && random.Next(4) == 0;
			return new DeviceItem($"{i}", $"Device {i}", i == 0 ? sourceStatus : (DeviceStatus)random.Next(1, 3), 0, isListener)
			{
				LagMilliseconds = random.Next(4) == 0 ? null : random.Next(1001),
				LeastDelayMilliseconds = isListener && random.Next(2) == 0 ? 50 * random.Next(11) : 0,
			};
		}).ToList();
}
