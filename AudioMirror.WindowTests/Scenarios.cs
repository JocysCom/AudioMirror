using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using JocysCom.AudioMirror.Audio;
using JocysCom.AudioMirror.Network;
using JocysCom.AudioMirror.Tests;
using JocysCom.ClassLibrary.Controls.Themes;

namespace JocysCom.AudioMirror.WindowTests;

/// <summary>
/// The user’s situations, each played through in the window’s own code: made-up devices, players and listeners, and checks of what
/// the window shows, says, saves and plays. The checks compare short texts, made by the <see cref="Stage"/>:
/// “source 0/empty none, buds 221/0 green”: the rows that play, each with its delay, then its Sync with that cell’s colour;
/// “-598 yellow, -598 yellow, -598 yellow, empty none”: the boxes of audio delays with their colours: the window’s own, then VLC’s,
/// MPC-HC’s and mpv’s, which is not installed here;
/// “-598 saved -598”: the audio delay in use, then the one in the settings file;
/// “352/221 saved 352/221”: a row’s lag and delay, then those in the settings file;
/// “buds 221, phone 150”: the delays that the sound itself has.
/// Lags and delays are milliseconds. A copy plays 25 ms after the source by itself: a lag of 352 and a delay of 221 make 598.
/// </summary>
internal static class Scenarios
{
	private const int PerMillisecond = SimulatedAudio.SampleRate / 1000;

	/// <summary>The folder of the test run, for the settings file and the log’s files.</summary>
	public static string Folder { get; set; } = "";

	/// <summary>The devices: an adapter nobody hears as the source, earbuds, and a monitor that is not used.</summary>
	private static void Users(AppSettings settings)
	{
		settings.GetDevice("source").Silent = true;
		settings.PlayerDelay = -598;
		Target(settings, "buds", 352);
		settings.GetDevice("monitor").Enabled = false;
	}

	private static void Target(AppSettings settings, string id, int? lag, bool enabled = true, int least = 0)
	{
		var target = settings.GetDevice(id);
		(target.Enabled, target.LagMilliseconds, target.LeastDelayMilliseconds) = (enabled, lag, least);
	}

	/// <summary>The window opens with the delay kept from last time, and without one yet.</summary>
	internal static void FirstStart()
	{
		var phone = new Device();
		using (var stage = new Stage(Folder, prepare: s => { Users(s); Target(s, phone.ListenerId, 448, least: 150); }))
		{
			stage.Open("source", "buds", "monitor");
			stage.Is("source 0/empty none, buds 221/0 green", stage.Rows(), "the headphones alone, with the delay kept from last time");
			stage.Is("-598 yellow, -598 yellow, -598 yellow, empty none", stage.Boxes(), "longer than the headphones need");
			stage.Is("", stage.Said().Replace(LogFiles.Heading, "").Trim(), "nothing to say at the start");
			using var ear = stage.Join(phone);
			stage.Is("source 0/empty none, buds 221/0 green, phone 150/0 green", stage.Rows(), "with the phone, the headphones keep their delay");
			stage.Is("-598 green, -598 green, -598 green, empty none", stage.Boxes(), "just long enough for the phone");
			stage.Is("buds 221, phone 150", stage.Heard(ear), "the sound has these delays");
			stage.Is("0, 0", $"{stage.Vlc.Writes}, {stage.Mpc.Writes}", "no player was written to");
			stage.Holds(stage.Window.MpvDelayBox.Opacity < 1 && stage.Window.VlcDelayBox.Opacity == 1, "a missing player’s box is faded");
			stage.Holds(!stage.Window.MpvButton.IsEnabled && stage.Window.VlcButton.IsEnabled, "and its button is off");
			stage.Is("", stage.Animated(), "nothing turns or moves, which would keep the PC busy all the time");
		}
		using (var stage = new Stage(Folder, prepare: s => { Users(s); s.PlayerDelay = null; }))
		{
			stage.Open("source", "buds", "monitor");
			stage.Is("based on the largest lag: -377 green, -598 red, -598 red, empty none", $"{stage.Basis}: {stage.Boxes()}", "no delay kept yet: the largest lag’s, whatever the players have");
			stage.Is("source 0/empty none, buds 0/0 green", stage.Rows(), "the headphones go with it");
			stage.Is("-377 saved -377", stage.Used(), "it is saved");
		}
	}

	/// <summary>Why a device does not play: an icon after its name, and the words in the info panel under the mouse.</summary>
	internal static void Problems()
	{
		const string refused = "Headset Earphone (BT Dongle): Windows cannot use it now. If this lasts, reconnect it. Two audio adapters in one "
			+ "USB hub can cause this: plug one into another hub or straight into the PC.";
		const string column = "information: Device: System devices";
		var phone = new Device();
		using var stage = new Stage(Folder, prepare: s => { Users(s); Target(s, "dongle", 300); Target(s, phone.ListenerId, 448, least: 150); });
		stage.Audio["dongle"].Error = unchecked((int)0x88890004);
		stage.Open("source", "buds", "dongle", "monitor");
		using var ear = stage.Join(phone);
		stage.Said();
		stage.Engine.Start();
		stage.See(() => stage.Row("dongle").HasProblem, "the dongle’s problem");
		stage.Is("dongle error", stage.IconsShown(), "Windows refuses the dongle: an icon in its row alone");
		stage.Holds(!Stage.Descendants(stage.Window.DevicesGrid).OfType<TextBlock>().Any(t => t.IsVisible && t.Text.Contains("Windows")), "no words in the list");
		stage.Call("LogChanges");
		stage.Holds(stage.Said().Contains("Headset Earphone (BT Dongle): Enabled, lag 300 ms, delay 273 ms. Windows cannot use it now."), "the log has them");
		var before = stage.Panel();
		Stage.Wait(0.5);
		stage.Is(before, stage.Panel(), "the panel stays as it is while the mouse is elsewhere");
		stage.MouseTo(stage.Cell("buds", "Device"), 0.1);
		stage.Holds(stage.Panel().StartsWith(column), "the mouse on a name that has none: what the column is");
		stage.MouseTo(stage.Cell("dongle", "Device"), 0.1);
		stage.Is("error: " + refused, stage.Panel(), "the mouse on its name");
		stage.MouseTo(stage.Icon("dongle")!);
		stage.Is("error: " + refused, stage.Panel(), "on the icon");
		stage.MouseTo(stage.Cell("dongle", "Volume"));
		stage.Holds(stage.Panel().StartsWith("information: Volume: "), "on its volume: what the volume is");
		stage.MouseTo(stage.Cell("dongle", "Status"));
		stage.Is("error: " + refused, stage.Panel(), "on its red status");
		stage.MouseTo(stage.Cell("dongle", "Device"), 0.9);
		stage.Is("error: " + refused, stage.Panel(), "beside the name, in its cell");
		// The user plugs it into another hub, and the mouse stays where it is.
		stage.Audio["dongle"].Error = 0;
		stage.See(() => !stage.Row("dongle").HasProblem, "the dongle to play");
		Stage.Wait(0.5);
		stage.Is("", stage.IconsShown(), "it plays: no icon");
		stage.Holds(stage.Panel().StartsWith(column), "and under the mouse the panel no longer says what was wrong");
		stage.Audio["dongle"].Error = unchecked((int)0x8889000A);
		stage.Audio.Source.PlaysMusic = true;
		stage.See(() => { stage.Audio.Pass(); return stage.Row("dongle").HasProblem; }, "the dongle to fail");
		Stage.Wait(0.5);
		stage.Is("dongle error", stage.IconsShown(), "another program takes it");
		stage.Is("error: Headset Earphone (BT Dongle): Another program has it to itself, in exclusive mode: close that program.", stage.Panel(),
			"the panel says so by itself, as the mouse is there");
		stage.Audio["dongle"].Error = 0;
		stage.See(() => !stage.Row("dongle").HasProblem, "the dongle to play again");
		// The phone’s page is opened again, and nobody has pressed Listen yet.
		ear.Playing = false;
		stage.See(() => stage.Row(phone.ListenerId).HasProblem, "the phone’s problem");
		stage.Is("phone warning", stage.IconsShown(), "a phone that waits for its user: a warning");
		stage.MouseTo(stage.Cell(phone.ListenerId, "Device"), 0.1);
		stage.Is("warning: Android (Chrome): Not playing: press ‘Listen’ in its browser, and keep the page open.", stage.Panel().Replace(" at 127.0.0.1", ""), "the same in the panel");
		ear.Playing = true;
		stage.See(() => !stage.Row(phone.ListenerId).HasProblem, "the phone to play");
		stage.MouseTo(stage.Window.InfoPanel.RightIcon);
		stage.MouseTo(stage.Window.ConfigureButton);
		stage.Holds(stage.Panel().StartsWith("information: CONFIGURE: "), "off the list, the panel is the other controls’ again");
	}

	/// <summary>
	/// A phone and the headphones leave and come back: nothing changes for the others, for the players or for the delay, with
	/// Auto configure off or on.
	/// </summary>
	internal static void ComesAndGoes()
	{
		foreach (var automatic in new[] { false, true })
		{
			var phone = new Device();
			using var stage = new Stage(Folder, prepare: s => { Users(s); Target(s, phone.ListenerId, 448, least: 150); s.AutoConfigure = automatic; });
			Stage.Note($"- Auto configure {(automatic ? "on" : "off")}");
			stage.Open("source", "buds", "monitor");
			var ear = stage.Join(phone);
			stage.Said();
			stage.Leave(ear);
			stage.Is("source 0/empty none, buds 221/0 green", stage.Rows(), "the phone left: the headphones are as before");
			stage.Is("-598 yellow, -598 yellow, -598 yellow, empty none", stage.Boxes(), "no red");
			stage.Is("", stage.Said(), "nothing to do or say");
			ListenerSession? replaced = null;
			stage.Hub.Joined += (s, session) => replaced ??= session;
			ear = stage.Join(phone);
			stage.Is("source 0/empty none, buds 221/0 green, phone 150/0 green", stage.Rows(), "it is back as it was");
			stage.Is("‘Android (Chrome)’ joined to listen.", stage.Said(), "only that it joined");
			// Its page opened again: the new connection takes the old one’s place. The old one’s end can be heard only after.
			var again = stage.Join(phone);
			stage.Call("RemoveListener", replaced ?? throw new InvalidOperationException("The phone did not join."));
			stage.Is("source 0/empty none, buds 221/0 green, phone 150/0 green", stage.Rows(), "the old connection ended late: the row stays");
			stage.Said();
			ear.Dispose();
			ear = again;
			stage.Change("source", "monitor");
			stage.Is("source 0/empty none, phone 150/0 green", stage.Rows(), "the headphones left: the phone is as before");
			stage.Change("source", "buds", "monitor");
			stage.Is("source 0/empty none, buds 221/0 green, phone 150/0 green", stage.Rows(), "the headphones are back as they were");
			stage.Is("", stage.Said(), "nothing to do or say");
			stage.Row("buds").Status = DeviceStatus.Disabled;
			stage.Is("source 0/empty none, phone 150/0 green", stage.Rows(), "disabled");
			stage.Row("buds").Status = DeviceStatus.Enabled;
			stage.Is("source 0/empty none, buds 221/0 green, phone 150/0 green", stage.Rows(), "enabled again");
			stage.Is("0, 0", $"{stage.Vlc.Writes}, {stage.Mpc.Writes}", "no player was written to in all this");
			stage.Is("-598", stage.Settings.PlayerDelay.ToString(), "and the delay is the one it was");
			ear.Dispose();
		}
	}

	/// <summary>
	/// A phone that may listen keeps its row while it is not connected: greyed in its place, waited for by nobody, with only Forget
	/// working, and noted once as disconnected. It comes back to the same row.
	/// </summary>
	internal static void AwayPhones()
	{
		var (phone, other, before) = (new Device(), new Device(), new Device());
		using var stage = new Stage(Folder, prepare: s =>
		{
			Users(s);
			Target(s, phone.ListenerId, 448, least: 150);
			Target(s, other.ListenerId, 300, least: 150);
			// Paired on another day, and its settings since let go.
			s.Listeners.Known.Add(new KnownListener { Id = before.ListenerId, PublicKey = Convert.ToBase64String(before.PublicKey) });
		});
		stage.Open("source", "buds", "monitor");
		stage.Call("ShowKnownListeners");
		stage.Is("source, buds, monitor, before away", Order(), "a device paired before is listed");
		stage.Is("Device (browser), Disabled", $"{stage.Row(before.ListenerId).Name}, {stage.Row(before.ListenerId).Status}",
			"named as the page names a device it knows nothing of, and off until it joins");
		stage.Is("source 0/empty none, buds 221/0 green", stage.Rows(), "it plays nothing");
		var ear = stage.Join(phone);
		var otherEar = stage.Join(other);
		stage.Is("source, buds, monitor, before away, phone, other", Order(), "two phones joined");
		stage.Is("source 0/empty none, buds 221/0 green, phone 150/0 green, phone 298/0 green", stage.Rows(), "both play");
		stage.Is("-598 green, -598 green, -598 green, empty none", stage.Boxes(), "the delay is just long enough for the first phone");
		stage.Changes();
		stage.Said();

		Stage.Note("- the first phone leaves");
		var name = stage.Row(phone.ListenerId).Name;
		stage.Leave(ear);
		stage.Is("source, buds, monitor, before away, phone away, other", Order(), "its row stays in its place");
		stage.Is($"{name}, 448/150 saved 448/150", $"{stage.Row(phone.ListenerId).Name}, {stage.Numbers(phone.ListenerId)}",
			"with its name, lag and delay");
		stage.Is("source 0/empty none, buds 221/0 green, phone 298/0 green", stage.Rows(), "it plays nothing");
		stage.Is("-598 yellow, -598 yellow, -598 yellow, empty none", stage.Boxes(), "nothing waits for it: no red");
		stage.Holds(!Part(phone, "Status").IsEnabled && !stage.Box(phone.ListenerId, "Lag").IsEnabled
			&& !stage.Box(phone.ListenerId, "Delay").IsEnabled && Part(phone, "Forget").IsEnabled, "only its Forget works");
		stage.Changes();
		stage.Is("Android (Chrome): disconnected", stage.Said(), "the log notes it");
		stage.Changes();
		stage.Is("", stage.Said(), "once");

		Stage.Note("- it comes back");
		var row = stage.Row(phone.ListenerId);
		ear = stage.Join(phone);
		stage.Is("source, buds, monitor, before away, phone, other", Order(), "back in its place");
		stage.Holds(!ReferenceEquals(row, stage.Row(phone.ListenerId)), "with a row of its connection");
		stage.Is("source 0/empty none, buds 221/0 green, phone 150/0 green, phone 298/0 green", stage.Rows(), "it plays as before");
		stage.Is("-598 green, -598 green, -598 green, empty none", stage.Boxes(), "and is waited for again");
		stage.Is("‘Android (Chrome)’ joined to listen.", stage.Said(), "only that it joined");

		Stage.Note("- forgotten while it is away");
		stage.Leave(ear);
		stage.Changes();
		stage.Said();
		stage.Call("ForgetButton_Click", new Button { DataContext = stage.Row(phone.ListenerId) }, new RoutedEventArgs());
		stage.Is("source, buds, monitor, before away, other", Order(), "its row goes at once");
		stage.Holds(stage.Settings.Listeners.Known.All(k => k.Id != phone.ListenerId)
			&& AppSettings.Load(AppSettings.DefaultPath).Listeners.Known.All(k => k.Id != phone.ListenerId), "it may listen no more");
		stage.Changes();
		stage.Is("‘Android (Chrome)’ is forgotten: it needs the QR code or the key to come back.", stage.Said(),
			"said, and not noted as disconnected again");

		Stage.Note("- listening off");
		var otherName = stage.Row(other.ListenerId).Name;
		stage.Settings.Listeners.Enabled = false;
		stage.Call("ShowKnownListeners");
		stage.Is("source, buds, monitor, other", Order(), "no device away is listed");
		stage.Leave(otherEar);
		stage.Is("source, buds, monitor", Order(), "a phone that leaves then goes");
		stage.Settings.Listeners.Enabled = true;
		stage.Call("ShowKnownListeners");
		stage.Is("source, buds, monitor, before away, other away", Order(), "on again, the devices that may listen are back");
		stage.Is($"Device (browser), {otherName}", $"{stage.Row(before.ListenerId).Name}, {stage.Row(other.ListenerId).Name}",
			"each named as when it last listened");
		stage.Row("buds").Status = DeviceStatus.Disabled;
		stage.Is("green", stage.Dot(stage.Window.DevicesDot), "only a phone that is away is enabled: the Devices tab’s dot says the source plays alone");
		stage.Row("buds").Status = DeviceStatus.Enabled;
		stage.Is("yellow", stage.Dot(stage.Window.DevicesDot), "the headphones play again");
		stage.Change("buds", "monitor");
		stage.Is("grey", stage.Dot(stage.Window.DevicesDot), "no device is the source");

		string Order() => string.Join(", ", stage.Items.Select(i => !i.IsListener ? i.DeviceId
			: (i.DeviceId == phone.ListenerId ? "phone" : i.DeviceId == other.ListenerId ? "other" : "before") + (i.IsAway ? " away" : "")));
		Control Part(Device device, string column) => Stage.Descendants(stage.Cell(device.ListenerId, column)).OfType<Control>().First(c => c.IsVisible);
	}

	/// <summary>
	/// A device that may listen keeps its lag and its place in time however many others join after it, connected or away. Of the
	/// devices that may no more, only the latest keep theirs.
	/// </summary>
	internal static void ManyPhones()
	{
		var (phones, forgotten) = (Enumerable.Range(0, 22).Select(_ => new Device()).ToList(), Enumerable.Range(0, 25).Select(_ => new Device()).ToList());
		using var stage = new Stage(Folder, prepare: s =>
		{
			Users(s);
			foreach (var device in forgotten)
				Target(s, device.ListenerId, 300);
			Target(s, phones[0].ListenerId, 448, least: 150);
			s.Listeners.Known = phones.Select(p => new KnownListener { Id = p.ListenerId, PublicKey = Convert.ToBase64String(p.PublicKey) }).ToList();
		});
		stage.Open("source", "buds", "monitor");
		var ears = phones.Select((phone, i) => stage.Join(phone, $"127.0.0.{i + 1}")).ToList();
		stage.Is("Enabled 448/150 saved 448/150", First(), "21 phones joined after the first one: it has its own lag and delay");
		stage.Leave(ears[0]);
		stage.Is("Enabled 448/150 saved 448/150", First(), "it left: they are kept");
		ears[0] = stage.Join(phones[0]);
		stage.Is("Enabled 448/150 saved 448/150", First(), "it is back, and plays as before");
		stage.Is("20, the latest", $"{Kept().Count}{(Kept().SequenceEqual(forgotten.Skip(5)) ? ", the latest" : "")}", "of the forgotten ones’ settings");
		ears.ForEach(ear => ear.Dispose());

		string First() => $"{stage.Row(phones[0].ListenerId).Status} {stage.Numbers(phones[0].ListenerId)}";
		List<Device> Kept() => forgotten.Where(d => stage.Settings.Devices.Any(t => t.DeviceId == d.ListenerId)).ToList();
	}

	/// <summary>
	/// A device slower than the delay allows connects: it alone is red, until CONFIGURE lines everything up. Only the players that
	/// need it are set.
	/// </summary>
	internal static void ASlowerDevice()
	{
		var phone = new Device();
		using var stage = new Stage(Folder, prepare: s => { Users(s); Target(s, phone.ListenerId, 448, least: 150); Target(s, "slow", 700); });
		stage.Open("source", "buds", "monitor");
		using var ear = stage.Join(phone);
		stage.Said();
		stage.Change("source", "buds", "slow", "monitor");
		stage.Is("source 0/empty none, buds 221/0 green, slow 0/+127 red, phone 150/0 green", stage.Rows(), "the slow one alone is red");
		stage.Is("-598 red, -598 red, -598 red, empty none", stage.Boxes(), "every player’s delay is too short");
		stage.Is("", stage.Said(), "without Auto configure, nothing is done");
		stage.Click(stage.Window.ConfigureButton);
		stage.Is("Video players need -725 ms. VLC: -725 ms. MPC-HC: -725 ms.", stage.Said(), "CONFIGURE");
		stage.Is("source 0/empty none, buds 348/0 green, slow 0/0 green, phone 277/0 green", stage.Rows(), "all in sync");
		stage.Is("buds 348, slow 0, phone 277", stage.Heard(ear), "and so is the sound");
		stage.Is("-725 green, -725 green, -725 green, empty none", stage.Boxes(), "all green");
		stage.Click(stage.Window.ConfigureButton);
		stage.Is("Everything is in sync already.", stage.Said(), "CONFIGURE again");
		stage.Change("source", "buds", "monitor");
		stage.Is("source 0/empty none, buds 348/0 green, phone 277/0 green", stage.Rows(), "the slow one left: nothing else changes");
		stage.Is("-725 yellow, -725 yellow, -725 yellow, empty none", stage.Boxes(), "longer than needed");
		stage.Is("1, 1", $"{stage.Vlc.Writes}, {stage.Mpc.Writes}", "each player was written to once");
		// CONFIGURE is the user’s own decision: the shortest at once, also while VLC is open.
		stage.Vlc.Open = true;
		stage.Click(stage.Window.ConfigureButton);
		stage.Is("Warning: Video players need -598 ms. VLC is open: close it and try again. MPC-HC: -598 ms.", stage.Said(), "CONFIGURE while VLC is open");
		stage.Is("source 0/empty none, buds 221/0 green, phone 150/0 green", stage.Rows(), "the shortest: what the largest lag left needs, the phone’s");
		stage.Is("-598 green, -725 red, -598 green, empty none", stage.Boxes(), "VLC is still to set");
		stage.Vlc.Open = false;
		stage.Call("WatchAwaitedPlayers");
		stage.Is("", stage.Said(), "VLC closed: without Auto configure, nothing happens by itself");
		stage.Click(stage.Window.ConfigureButton);
		stage.Is("VLC: -598 ms.", stage.Said(), "CONFIGURE sets it");
		// One player alone has another delay: it alone is set.
		stage.Mpc.Delay = -100;
		stage.Call("ReadPlayers");
		stage.Is("-598 green, -598 green, -100 red, empty none", stage.Boxes(), "the other player differs");
		stage.Click(stage.Window.ConfigureButton);
		stage.Is("MPC-HC: -598 ms.", stage.Said(), "it gets what VLC has");
		// Close enough: left alone.
		stage.Mpc.Delay = -630;
		stage.Click(stage.Window.ConfigureButton);
		stage.Is("-598 green, -598 green, -630 green, empty none", stage.Boxes(), "32 ms apart is close enough");
		stage.Is("Everything is in sync already.", stage.Said(), "and nothing to do");
		// Open players: CONFIGURE lines the devices up, and says which to close.
		stage.Vlc.Open = true;
		stage.Change("source", "buds", "slow", "monitor");
		stage.Said();
		stage.Click(stage.Window.ConfigureButton);
		stage.Is("Warning: Video players need -725 ms. VLC is open: close it and try again. MPC-HC: -725 ms.", stage.Said(), "a player that is open, and something red");
		stage.Is("-725 green, -598 red, -725 green, empty none", stage.Boxes(), "the open one is 127 ms late");
	}

	/// <summary>What Auto configure does by itself, what it leaves as it is, and when it waits for a player to be closed.</summary>
	internal static void Automatic()
	{
		var phone = new Device();
		using var stage = new Stage(Folder, prepare: s => { Users(s); Target(s, phone.ListenerId, 448, least: 150); Target(s, "slow", 700); });
		stage.Open("source", "buds", "monitor");
		stage.Said();
		stage.Holds(stage.Window.AutoConfigureCheckBox.IsChecked == false, "Auto configure is off at first");
		stage.Use(stage.Window.AutoConfigureCheckBox);
		stage.Holds(AppSettings.Load(AppSettings.DefaultPath).AutoConfigure, "ticked, it is saved");
		stage.Is("", stage.Said(), "all in sync: nothing to do");
		stage.Change("source", "buds", "slow", "monitor");
		stage.Is("Configured automatically. Video players need -725 ms. VLC: -725 ms. MPC-HC: -725 ms.", stage.Said(), "a slower one connects");
		stage.Is("source 0/empty none, buds 348/0 green, slow 0/0 green", stage.Rows(), "all in sync");
		using var ear = stage.Join(phone);
		stage.Is("‘Android (Chrome)’ can listen from now on: tap ‘Listen’ there. | ‘Android (Chrome)’ joined to listen.", stage.Said(), "a phone that fits in joins: nothing else");
		stage.Is("source 0/empty none, buds 348/0 green, slow 0/0 green, phone 277/0 green", stage.Rows(), "it has the delay that goes with the rest");
		// While a video plays.
		stage.Vlc.Open = true;
		stage.Row("slow").LagMilliseconds = 900;
		// As the lag window’s own code does after a lag is saved: for a listener that joined meanwhile.
		stage.Call("QueueAutoConfigure", true);
		stage.Is("‘Auto configure’ waits until you close VLC.", stage.Said(), "a new lag while VLC is open: said once");
		stage.Is("source 0/empty none, buds 348/0 green, slow 0/+200 red, phone 277/0 green", stage.Rows(), "the others stay in sync with the video");
		stage.Is("1, 1", $"{stage.Vlc.Writes}, {stage.Mpc.Writes}", "no player was written to");
		stage.Call("WatchAwaitedPlayers");
		stage.Is("", stage.Said(), "it waits without a word");
		stage.Mpc.Open = true;
		stage.Vlc.Open = false;
		stage.Call("WatchAwaitedPlayers");
		stage.Is("‘Auto configure’ waits until you close MPC-HC.", stage.Said(), "now the other one is open");
		stage.Mpc.Open = false;
		stage.Call("WatchAwaitedPlayers");
		stage.Is("Configured automatically. Video players need -925 ms. VLC: -925 ms. MPC-HC: -925 ms.", stage.Said(), "both closed");
		stage.Is("source 0/empty none, buds 548/0 green, slow 0/0 green, phone 477/0 green", stage.Rows(), "all in sync");
		stage.Call("WatchAwaitedPlayers");
		stage.Is("", stage.Said(), "and then no more");
		// A player that needs nothing may stay open.
		stage.Mpc.Open = true;
		stage.Row("buds").LagMilliseconds = 400;
		stage.Is("", stage.Said(), "a new lag that fits in");
		stage.Is("source 0/empty none, buds 500/0 green, slow 0/0 green, phone 477/0 green", stage.Rows(), "its delay alone changes");
		stage.Mpc.Open = false;
		// Switched off again while it waits.
		stage.Vlc.Open = true;
		stage.Row("slow").LagMilliseconds = 1200;
		stage.Is("‘Auto configure’ waits until you close VLC.", stage.Said(), "waiting");
		stage.Use(stage.Window.AutoConfigureCheckBox);
		stage.Vlc.Open = false;
		stage.Call("WatchAwaitedPlayers");
		stage.Is("", stage.Said(), "unticked while it waited: nothing happens");
		stage.Is("-925 red, -925 red, -925 red, empty none", stage.Boxes(), "red is left for the user");
		// Ticked again, it starts with what is out of sync.
		stage.Use(stage.Window.AutoConfigureCheckBox);
		stage.Is("Configured automatically. Video players need -1225 ms. VLC: -1225 ms. MPC-HC: -1225 ms.", stage.Said(), "ticked again");
		// CONFIGURE with an open player, then closed: done without another press.
		stage.Vlc.Open = true;
		stage.Settings.AutoConfigure = false;
		stage.Row("slow").LagMilliseconds = 1300;
		stage.Settings.AutoConfigure = true;
		stage.Click(stage.Window.ConfigureButton);
		stage.Is("Warning: Video players need -1325 ms. VLC is open: close it and try again. MPC-HC: -1325 ms.", stage.Said(), "CONFIGURE with an open player");
		stage.Vlc.Open = false;
		stage.Call("WatchAwaitedPlayers");
		stage.Is("Configured automatically. VLC: -1325 ms.", stage.Said(), "set once it is closed");
		stage.Is("-1325 green, -1325 green, -1325 green, empty none", stage.Boxes(), "all green");
		// The slowest leaves: what is in sync is not configured again.
		stage.Change("source", "buds", "monitor");
		stage.Is("source 0/empty none, buds 900/0 green, phone 877/0 green", stage.Rows(), "the slowest left: the others are as they were");
		stage.Is("-1325 yellow, -1325 yellow, -1325 yellow, empty none", stage.Boxes(), "longer than needed");
		stage.Is("", stage.Said(), "Auto configure does nothing");
		// A lag saved is followed by what CONFIGURE does, so the delay gets shorter too: but not while someone watches.
		stage.Vlc.Open = true;
		stage.Row("buds").LagMilliseconds = 352;
		stage.Is("‘Auto configure’ waits until you close VLC.", stage.Said(), "a lag saved, and a delay longer than needed");
		stage.Is("source 0/empty none, buds 948/0 green, phone 877/0 green", stage.Rows(), "whoever watches stays in sync");
		stage.Is("-1325 yellow, -1325 yellow, -1325 yellow, empty none", stage.Boxes(), "nothing is red");
		stage.Change("source", "monitor");
		stage.Change("source", "buds", "monitor");
		stage.Is("‘Auto configure’ waits until you close VLC.", stage.Said(), "a device that connects meanwhile does not end the waiting");
		stage.Vlc.Open = false;
		stage.Call("WatchAwaitedPlayers");
		stage.Is("Configured automatically. Video players need -598 ms. VLC: -598 ms. MPC-HC: -598 ms.", stage.Said(), "closed: the delay gets shorter");
		stage.Is("source 0/empty none, buds 221/0 green, phone 150/0 green", stage.Rows(), "all in sync");
		// Devices that come and go shorten nothing.
		stage.Change("source", "buds", "slow", "monitor");
		stage.Is("Configured automatically. Video players need -1325 ms. VLC: -1325 ms. MPC-HC: -1325 ms.", stage.Said(), "the slowest is back");
		stage.Change("source", "buds", "monitor");
		stage.Change("source", "monitor");
		stage.Change("source", "buds", "monitor");
		stage.Is(", -1325 yellow, -1325 yellow, -1325 yellow, empty none", $"{stage.Said()}, {stage.Boxes()}", "it left, and the headphones came back in sync: nothing to do");
		// The user set one player back: it alone gets the delay in use, longer than needed as it is. At first its settings cannot
		// be written: nothing is configured, and nothing says it was.
		stage.Mpc.Delay = 0;
		stage.Mpc.Refusal = new UnauthorizedAccessException("Access is denied.");
		stage.Change("source", "monitor");
		stage.Change("source", "buds", "monitor");
		stage.Is("Error: MPC-HC’s settings were not changed: Access is denied.", stage.Said(), "a player that cannot be written: only that is said");
		stage.Mpc.Refusal = null;
		stage.Change("source", "monitor");
		stage.Change("source", "buds", "monitor");
		stage.Is("Configured automatically. MPC-HC: -1325 ms.", stage.Said(), "only a player is out of sync: the delay stays");
		stage.Is("-1325 yellow, -1325 yellow, -1325 yellow, empty none", stage.Boxes(), "as everything that was in sync");
		stage.Row("buds").Status = DeviceStatus.Disabled;
		stage.Row("buds").Status = DeviceStatus.Enabled;
		stage.Is(", -1325 yellow, -1325 yellow, -1325 yellow, empty none", $"{stage.Said()}, {stage.Boxes()}", "nor for one switched off and on");
		stage.Use(stage.Window.AutoConfigureCheckBox);
		stage.Row("buds").LagMilliseconds = 360;
		stage.Use(stage.Window.AutoConfigureCheckBox);
		stage.Is(", -1325 yellow, -1325 yellow, -1325 yellow, empty none", $"{stage.Said()}, {stage.Boxes()}", "nor for a lag saved while it was not ticked");
		// CONFIGURE is the user’s own decision, also while someone watches.
		stage.Vlc.Open = true;
		stage.Click(stage.Window.ConfigureButton);
		stage.Is("Warning: Video players need -598 ms. VLC is open: close it and try again. MPC-HC: -598 ms.", stage.Said(), "CONFIGURE while VLC is open");
		stage.Vlc.Open = false;
		stage.Call("WatchAwaitedPlayers");
		stage.Is("Configured automatically. VLC: -598 ms.", stage.Said(), "closed: done without another press");
		stage.Is("source 0/empty none, buds 213/0 green, phone 150/0 green", stage.Rows(), "all in sync");
	}

	/// <summary>
	/// An audio delay typed by the user: how good it is shows at each key, and it is used a second after the last one, or at once with
	/// Enter, on leaving the box or before a button.
	/// </summary>
	internal static void TypedDelays()
	{
		const string slowest = "Too slow for the fixed delay: ‘Headphones (Bluetooth Earbuds 2)’, ‘Headphones (Old Bluetooth)’, ‘Android (Chrome)’. It would have to be -725 ms.";
		var phone = new Device();
		using var stage = new Stage(Folder, prepare: s => { Users(s); Target(s, phone.ListenerId, 448, least: 150); Target(s, "slow", 700); });
		var box = stage.Window.PlayerDelayBox;
		stage.Open("source", "buds", "monitor");
		using var ear = stage.Join(phone);
		stage.Changes();
		stage.Said();
		Stage.Note("- key by key");
		// How good the number is shows at each key.
		var seen = new List<string>();
		stage.Keys("-2000", each: () => seen.Add($"{box.Text}: {stage.Basis}; {stage.Boxes()}; {stage.Rows()}"));
		stage.Is("-: based on the largest lag; - none, -598 green, -598 green, empty none; source 0/empty none, buds 221/0 green, phone 150/0 green", seen[0], "a lone minus sign is no number yet: no colour");
		stage.Is("-2: based on a fixed delay; -2 red, -598 red, -598 red, empty none; source 0/empty none, buds 0/+375 red, phone 150/+596 red", seen[1], "too short, and red");
		stage.Is("-200: based on a fixed delay; -200 red, -598 red, -598 red, empty none; source 0/empty none, buds 0/+177 red, phone 150/+398 red", seen[3], "still too short");
		stage.Is("-2000: based on a fixed delay; -2000 yellow, -598 red, -598 red, empty none; source 0/empty none, buds 1623/0 green, phone 1552/0 green", seen[4], "long enough: the devices fit in");
		stage.Changes();
		stage.Is("buds 221, phone 150; -598 saved -598; ", $"{stage.Heard(ear)}; {stage.Used()}; {stage.Said()}", "the sound, the settings and the log wait for the user to stop typing");
		Stage.Wait(0.6);
		stage.Is("buds 221, phone 150", stage.Heard(ear), "not half a second later");
		stage.Keys("0", over: false);
		box.Text = "-2000";
		Stage.Wait(0.6);
		stage.Is("buds 221, phone 150; -598 saved -598", $"{stage.Heard(ear)}; {stage.Used()}", "another key: they wait for a whole second again");
		Stage.Wait(0.7);
		stage.Is("buds 1623, phone 1552; -2000 fixed saved -2000 fixed; ", $"{stage.Heard(ear)}; {stage.Used()}; {stage.Said()}", "then all follow, without Enter");
		stage.Is("(True, 150), (True, 1552)", string.Join(", ", ear.Configs.Where(c => c.Enabled)), "the phone got the last number only");
		stage.Changes();
		stage.Holds(stage.Said().Contains("Audio delay for video players: -2000 ms, fixed"), "the log has it");
		stage.Holds(box.IsKeyboardFocused, "the keyboard stays in the box");
		stage.Click(stage.Window.ConfigureButton);
		stage.Is("VLC: -2000 ms. MPC-HC: -2000 ms.", stage.Said(), "CONFIGURE sets the players and keeps the delay");
		stage.Is("-2000 yellow, -2000 yellow, -2000 yellow, empty none", stage.Boxes(), "in sync, longer than needed");
		stage.Change("source", "buds", "slow", "monitor");
		stage.Is("source 0/empty none, buds 1623/0 green, slow 1275/0 green, phone 1552/0 green", stage.Rows(), "a slow one fits in at once");
		stage.Is("", stage.Said(), "with nothing to configure");
		stage.Is("1, 1", $"{stage.Vlc.Writes}, {stage.Mpc.Writes}", "each player was written to once");
		Stage.Note("- Enter and leaving the box");
		stage.Type("-1200");
		stage.Press(Key.Enter);
		stage.Is("-1200 fixed saved -1200 fixed", stage.Used(), "Enter uses it at once");
		// The minus sign of the Help tab.
		stage.Type("−1500");
		stage.Click(stage.Window.ConfigureButton);
		stage.Is("VLC: -1500 ms. MPC-HC: -1500 ms.", stage.Said(), "typed, then CONFIGURE at once");
		stage.Is("-1500 yellow, -1500 yellow, -1500 yellow, empty none", stage.Boxes(), "used");
		stage.Type("-1600");
		stage.Use(stage.Window.ConfigureButton);
		stage.Is("VLC: -1600 ms. MPC-HC: -1600 ms.", stage.Said(), "with Alt and the letter too");
		stage.Type("-1500");
		stage.Click(stage.Window.ConfigureButton);
		stage.Said();
		Stage.Note("- no number");
		stage.Type("abc");
		stage.Is("abc none, -1500 yellow, -1500 yellow, empty none", stage.Boxes(), "no number, no colour");
		Stage.Wait(1.3);
		stage.Is("abc, -1500 fixed saved -1500 fixed", $"{box.Text}, {stage.Used()}", "it stays to be corrected, and nothing is used");
		stage.Press(Key.Enter);
		stage.Is("Warning: Type the delay in milliseconds, such as -180, or choose ‘based on the largest lag’.", stage.Said(), "Enter says what to type");
		stage.Is("abc", box.Text, "and it stays");
		stage.Press(Key.Escape);
		stage.Is("-1500 yellow, -1500 yellow, -1500 yellow, empty none", stage.Boxes(), "Escape puts the delay back, with its colour");
		stage.Type("abc");
		Keyboard.Focus(stage.Window.ConfigureButton);
		Stage.Pump();
		stage.Is("-1500 yellow, -1500 yellow, -1500 yellow, empty none, ", $"{stage.Boxes()}, {stage.Said()}", "leaving the box puts it back too");
		// Cleared with Backspace: the digits left on the way are not what the user wants.
		Keyboard.Focus(box);
		foreach (var rest in new[] { "-150", "-15", "-1", "-", "" })
		{
			box.Text = rest;
			Stage.Pump();
		}
		stage.Is("empty none, -1500 yellow, -1500 yellow, empty none", stage.Boxes(), "cleared: no colour");
		Stage.Wait(1.3);
		stage.Is("buds 1123, slow 775, phone 1052; -1500 fixed saved -1500 fixed", $"{stage.Heard(ear)}; {stage.Used()}", "nothing is used");
		Keyboard.Focus(stage.Window.ConfigureButton);
		Stage.Pump();
		stage.Is("-1500 yellow, -1500 yellow, -1500 yellow, empty none, ", $"{stage.Boxes()}, {stage.Said()}", "and the delay in use is back");
		// A menu of the check’s own: the box’s real one would look at the user’s clipboard.
		var menu = box.ContextMenu = new ContextMenu { Items = { new MenuItem { Header = "Paste" } }, PlacementTarget = box };
		string? went = null;
		box.LostKeyboardFocus += (s, e) => went = e.NewFocus?.GetType().Name;
		stage.Type("");
		Stage.Pump();
		Open();
		stage.Is("MenuItem, ", $"{went}, {box.Text}", "cleared, then the box’s menu: still empty for what is pasted");
		Close();
		stage.Is("True, ", $"{box.IsKeyboardFocused}, {box.Text}", "the menu closed: the keyboard is back in the box, still empty");
		Keyboard.Focus(stage.Window.ConfigureButton);
		Stage.Pump();
		stage.Is("-1500", box.Text, "leaving it puts the delay back");
		stage.Type("-1400");
		Stage.Pump();
		Open();
		Stage.Wait(1.3);
		stage.Is("MenuItem, -1400 fixed saved -1400 fixed", $"{went}, {stage.Used()}", "a number is used after its second with the menu open too");
		Close();
		stage.Type("-1500");
		stage.Press(Key.Enter);
		stage.Said();
		box.ClearValue(FrameworkElement.ContextMenuProperty);
		stage.Type("");
		Keyboard.ClearFocus();
		Stage.Pump();
		stage.Is("", box.Text, "cleared, then another program: still empty for the number the user looks for there");
		Keyboard.Focus(box);
		stage.Press(Key.Escape);
		stage.Is("-1500", box.Text, "Escape puts the delay back");
		stage.Type("-1300");
		stage.Press(Key.Escape);
		Stage.Wait(1.3);
		stage.Is("-1500, -1500 fixed saved -1500 fixed, buds 1123, slow 775, phone 1052", $"{box.Text}, {stage.Used()}, {stage.Heard(ear)}", "Escape while a number waits: it is not used");
		Stage.Note("- 0, and the largest lag again");
		stage.Type("0");
		stage.Press(Key.Enter);
		stage.Is("Warning: " + slowest, stage.Said(), "0 is a number like any other");
		stage.Is("0 red, -1500 red, -1500 red, empty none", stage.Boxes(), "and red");
		stage.Click(stage.Window.VlcButton);
		stage.Is("VLC: reset to 0 ms.", stage.Said(), "a player’s button resets that player with it");
		stage.Choose(isFixed: false);
		stage.Is("based on the largest lag: -725 green, 0 red, -1500 red, empty none", $"{stage.Basis}: {stage.Boxes()}", "the largest lag chosen: its delay is in the box at once");
		stage.Is("source 0/empty none, buds 348/0 green, slow 0/0 green, phone 277/0 green", stage.Rows(), "the devices go with it");
		stage.Is("buds 348, slow 0, phone 277; -725 saved -725; ", $"{stage.Heard(ear)}; {stage.Used()}; {stage.Said()}", "and the sound, and the settings");
		// Longer than needed, it shows that the choice keeps the delay in use.
		stage.Change("source", "buds", "monitor");
		stage.Choose(isFixed: true);
		stage.Is("based on a fixed delay: -725 yellow, -725 fixed saved -725 fixed", $"{stage.Basis}: {stage.Boxes().Split(',')[0]}, {stage.Used()}", "a fixed delay chosen: the same one, fixed");
		stage.Change("source", "buds", "slow", "monitor");
		stage.Is("-725 green", stage.Boxes().Split(',')[0], "the slow one is back");
		Stage.Note("- a player’s button");
		stage.Type("-1000");
		stage.Click(stage.Window.MpcButton);
		stage.Is("MPC-HC: -1000 ms.", stage.Said(), "a delay typed and a player’s button");
		stage.Is("-1000 yellow, 0 red, -1000 yellow, empty none", stage.Boxes(), "the devices follow the new delay");
		stage.Type("-1100");
		stage.Use(stage.Window.VlcButton);
		stage.Is("VLC: -1100 ms.", stage.Said(), "with Alt and the letter too");
		Stage.Note("- what no device can wait for");
		stage.Keys("-99999");
		stage.Is("-99999 yellow", stage.Boxes().Split(',')[0], "as good as the longest there is");
		Stage.Wait(1.3);
		stage.Is($"{-LagAlignment.MostDelayMilliseconds}, 5", $"{box.Text}, {box.CaretIndex}", "the most there is, and the user can go on typing");
		const string longest = "Warning: The longest delay is -2500 ms: Audio Mirror can hold the sound back no longer.";
		stage.Is(longest, stage.Said(), "and why it is not the one typed");
		stage.Type("-3000");
		Stage.Wait(1.3);
		stage.Is("-2500; " + longest, $"{box.Text}; {stage.Said()}", "too long again, while the longest is in use: the same");
		stage.Keys("-3000");
		stage.Press(Key.Enter);
		stage.Is("-2500; " + longest, $"{box.Text}; {stage.Said()}", "and with Enter");
		stage.Type("500");
		stage.Press(Key.Enter);
		stage.Is("source 0/empty none, buds 0/+877 red, slow 0/+1225 red, phone 150/+1098 red", stage.Rows(), "the sign forgotten: plainly wrong");
		// Changed in the middle: the caret stays where the user is.
		stage.Keys("-1400");
		box.Select(2, 1);
		TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, box, "3"));
		Stage.Wait(1.3);
		stage.Is("-1300, 3, -1300 fixed saved -1300 fixed", $"{box.Text}, {box.CaretIndex}, {stage.Used()}", "a digit changed in the middle");
		Stage.Note("- while other things happen");
		stage.Said();
		stage.Type("-19");
		stage.Row("buds").LagMilliseconds = 300;
		stage.Is("-19", box.Text, "what is being typed stays");
		stage.Press(Key.Escape);
		stage.Is("source 0/empty none, buds 975/0 green, slow 575/0 green, phone 852/0 green; buds 975, slow 575, phone 852", $"{stage.Rows()}; {stage.Heard(ear)}",
			"a lag changed while a number was typed, and the number taken back: the sound is as the list says");
		stage.Row("buds").LagMilliseconds = 352;
		// With Auto configure, typing is enough.
		stage.Choose(isFixed: false);
		stage.Use(stage.Window.AutoConfigureCheckBox);
		stage.Is("Configured automatically. VLC: -725 ms. MPC-HC: -725 ms.", stage.Said(), "Auto configure ticked: the players get the largest lag’s delay");
		var before = stage.Vlc.Writes;
		stage.Type("-19");
		stage.Row("slow").LagMilliseconds = 900;
		stage.Is($"-19, {before}, ", $"{box.Text}, {stage.Vlc.Writes}, {stage.Said()}", "a larger lag while the user types: what is typed stays, and nothing is configured");
		stage.Press(Key.Escape);
		stage.Is("Configured automatically. Video players need -925 ms. VLC: -925 ms. MPC-HC: -925 ms.", stage.Said(), "the number taken back: configured then");
		stage.Vlc.Open = true;
		stage.Row("slow").LagMilliseconds = 700;
		stage.Is("‘Auto configure’ waits until you close VLC.", stage.Said(), "a smaller one while VLC is open");
		stage.Type("-");
		stage.Press(Key.Escape);
		stage.Is("", stage.Said(), "typing without a number: not said again");
		stage.Type("-19");
		stage.Vlc.Open = false;
		stage.Call("WatchAwaitedPlayers");
		stage.Is("-19, ", $"{box.Text}, {stage.Said()}", "VLC closed while the user types: what is typed stays");
		stage.Press(Key.Escape);
		stage.Is("Configured automatically. Video players need -725 ms. VLC: -725 ms. MPC-HC: -725 ms.", stage.Said(), "the number taken back: configured then, too");
		stage.Type("-1800");
		Stage.Wait(1.3);
		stage.Is("Configured automatically. VLC: -1800 ms. MPC-HC: -1800 ms.", stage.Said(), "a delay typed");
		stage.Is("based on a fixed delay: -1800 yellow, -1800 yellow, -1800 yellow, empty none", $"{stage.Basis}: {stage.Boxes()}", "kept as typed");
		var written = stage.Vlc.Writes;
		stage.Type("-18");
		stage.Change("source", "buds", "monitor");
		stage.Change("source", "buds", "slow", "monitor");
		stage.Is($"{written}, ", $"{stage.Vlc.Writes}, {stage.Said()}", "a device connects while the user types: no player gets half a number");
		stage.Type("-1850");
		Stage.Wait(1.3);
		stage.Is("Configured automatically. VLC: -1850 ms. MPC-HC: -1850 ms.", stage.Said(), "they get the whole one");
		Stage.Note("- closing");
		written = stage.Vlc.Writes;
		stage.Type("-1700");
		stage.Close();
		stage.Is("-1700 fixed saved -1700 fixed", stage.Used(), "closed at once: it is saved");
		Stage.Wait(1.3);
		stage.Is($"{written}", $"{stage.Vlc.Writes}", "and nothing is configured any more");

		// An open menu has the keyboard, and gives it back. On a hidden desktop it cannot catch the mouse, and so takes the keyboard
		// only when told to, and for a moment: the box hears the same.
		void Open()
		{
			(went, menu.IsOpen) = (null, true);
			Stage.Wait(0.3);
			Keyboard.Focus((MenuItem)menu.Items[0]);
			Stage.Pump();
		}
		void Close()
		{
			menu.IsOpen = false;
			Stage.Wait(0.3);
			Keyboard.Focus(box);
			Stage.Pump();
		}
	}

	/// <summary>Enter uses a lag typed in the list at once, in the last row too, and leaves the keyboard in the box; Escape puts the number back.</summary>
	internal static void EnterInTheList()
	{
		var phone = new Device();
		using var stage = new Stage(Folder, prepare: s => { Users(s); Target(s, phone.ListenerId, 448, least: 150); });
		stage.Open("source", "buds", "monitor");
		using var ear = stage.Join(phone);
		var (buds, last) = (stage.Box("buds", "Lag"), stage.Box(phone.ListenerId, "Lag"));
		stage.Keys("360", into: buds);
		stage.Press(Key.Enter);
		stage.Is("360", $"{stage.Row("buds").LagMilliseconds}", "Enter uses it at once");
		stage.Holds(buds.IsKeyboardFocused, "and leaves the keyboard in the box");
		stage.Keys("460", into: last);
		stage.Press(Key.Enter);
		stage.Is("460", $"{stage.Row(phone.ListenerId).LagMilliseconds}", "in the last row too");
		stage.Holds(last.IsKeyboardFocused, "where the keyboard stays in the box too");
		stage.Keys("470", into: last);
		stage.Press(Key.Escape);
		stage.Is("460 460", $"{last.Text} {stage.Row(phone.ListenerId).LagMilliseconds}", "Escape puts the number back");
		Stage.Wait(1.2);
		stage.Is("460", $"{stage.Row(phone.ListenerId).LagMilliseconds}", "and nothing comes of it later");
	}

	/// <summary>A lag or delay typed in the list, without Enter: a second after the last key, or at once on leaving the box and before a button.</summary>
	internal static void TypedInTheList()
	{
		var phone = new Device();
		using (var stage = new Stage(Folder, prepare: s =>
		{
			Users(s);
			Target(s, phone.ListenerId, null, least: 150);
			s.GetDevice(phone.ListenerId).DelayMilliseconds = 150;
			Target(s, "dongle", 1000);
		}))
		{
			stage.Open("source", "buds", "monitor");
			using var ear = stage.Join(phone);
			stage.Changes();
			stage.Said();
			var (lag, delay) = (stage.Box("buds", "Lag"), stage.Box("buds", "Delay"));
			Stage.Note("- key by key");
			stage.Is("352/221 saved 352/221; buds 221, phone 150", $"{stage.Numbers("buds")}; {stage.Heard(ear)}", "to begin with");
			stage.Keys("40", into: lag);
			Stage.Wait(0.6);
			stage.Keys("0", over: false, into: lag);
			Stage.Wait(0.6);
			stage.Changes();
			stage.Is("400; 352/221 saved 352/221; buds 221, phone 150; ", $"{lag.Text}; {stage.Numbers("buds")}; {stage.Heard(ear)}; {stage.Said()}", "half a number lines nothing up, and each key starts the second again");
			Stage.Wait(0.7);
			stage.Is("400/173 saved 400/173; buds 173, phone 150", $"{stage.Numbers("buds")}; {stage.Heard(ear)}", "a second after the last key all follow, without Enter");
			stage.Is("source 0/empty none, buds 173/0 green, phone 150/empty red", stage.Rows(), "the list too");
			stage.Holds(lag.IsKeyboardFocused, "the keyboard stays in the box");
			stage.Holds(stage.Get("_typingTimer") is DispatcherTimer { IsEnabled: false }, "and nothing waits any more");
			stage.Changes();
			stage.Is("Headphones (Bluetooth Earbuds 2): Enabled, lag 400 ms, delay 173 ms", stage.Said(), "the log has it once");
			Stage.Note("- at once");
			stage.Keys("420", into: lag);
			stage.Press(Key.Enter);
			stage.Is("420/153 saved 420/153; buds 153, phone 150", $"{stage.Numbers("buds")}; {stage.Heard(ear)}", "Enter");
			stage.Keys("430", into: lag);
			stage.GoTo(stage.Window.AutoConfigureCheckBox);
			stage.Is("430/143 saved 430/143; buds 143, phone 150", $"{stage.Numbers("buds")}; {stage.Heard(ear)}", "leaving the box");
			stage.Keys("700", into: lag);
			stage.Use(stage.Window.ConfigureButton);
			stage.Is("Warning: Video players need -725 ms. VLC: -725 ms. MPC-HC: -725 ms. Still to measure: ‘Android (Chrome)’.", stage.Said(), "CONFIGURE with Alt and the letter uses it first");
			stage.Keys("352", into: lag);
			stage.Use(stage.Window.VlcButton);
			stage.Is("352/348 saved 352/348", stage.Numbers("buds"), "a player’s button too");
			stage.Click(stage.Window.ConfigureButton);
			stage.Said();
			Stage.Note("- no number");
			stage.Keys("4x", into: lag);
			Stage.Wait(1.3);
			stage.Is("4x, True; 352/0 saved 352/0", $"{lag.Text}, {Validation.GetHasError(lag)}; {stage.Numbers("buds")}", "no number: marked, and nothing is used");
			stage.GoTo(stage.Window.ConfigureButton);
			stage.Is("352, False; 352/0 saved 352/0", $"{lag.Text}, {Validation.GetHasError(lag)}; {stage.Numbers("buds")}", "leaving the box puts the lag in use back");
			// As in the delay’s box: see there what a hidden desktop does with a menu.
			var menu = lag.ContextMenu = new ContextMenu { Items = { new MenuItem { Header = "Paste" } }, PlacementTarget = lag };
			stage.Keys("4x", into: lag);
			menu.IsOpen = true;
			Stage.Wait(0.3);
			Keyboard.Focus((MenuItem)menu.Items[0]);
			Stage.Pump();
			stage.Is("4x", lag.Text, "the box’s own menu does not put it back");
			menu.IsOpen = false;
			Stage.Wait(0.3);
			lag.ClearValue(FrameworkElement.ContextMenuProperty);
			stage.GoTo(stage.Window.ConfigureButton);
			stage.Is("352", lag.Text, "leaving the box does");
			Stage.Note("- cleared, and a delay typed");
			stage.Holds(delay.IsReadOnly, "with a lag, the delay is Audio Mirror’s");
			Empty(lag);
			stage.Is(", False; 352/0 saved 352/0, True", $"{lag.Text}, {Validation.GetHasError(lag)}; {stage.Numbers("buds")}, {delay.IsReadOnly}", "emptied: it waits for its new number, however long that takes");
			// As when another program gets the keyboard.
			Keyboard.ClearFocus();
			Stage.Wait(1.3);
			stage.Is(", False; 352/0 saved 352/0", $"{lag.Text}, {Validation.GetHasError(lag)}; {stage.Numbers("buds")}", "also while the user looks for it in another program");
			stage.GoTo(delay);
			stage.Is("none/0 saved none/0, False", $"{stage.Numbers("buds")}, {delay.IsReadOnly}", "left empty: no lag, and the delay is the user’s to type at once");
			Empty(delay);
			stage.Is(", False; none/0 saved none/0", $"{delay.Text}, {Validation.GetHasError(delay)}; {stage.Numbers("buds")}", "the delay’s box waits for a number too");
			stage.GoTo(lag);
			stage.Is("0, False; none/0 saved none/0", $"{delay.Text}, {Validation.GetHasError(delay)}; {stage.Numbers("buds")}", "left empty, it has the delay in use again");
			stage.Keys("300", into: delay);
			stage.Is("buds 0, phone 150", stage.Heard(ear), "a delay typed waits too");
			Stage.Wait(1.3);
			stage.Is("none/300 saved none/300; buds 300, phone 150", $"{stage.Numbers("buds")}; {stage.Heard(ear)}", "then it is heard");
			stage.Keys("310", into: delay);
			Keyboard.ClearFocus();
			Stage.Pump();
			stage.Is("none/300 saved none/300", stage.Numbers("buds"), "going to another program is not leaving the box");
			Stage.Wait(1.3);
			stage.Is("none/310 saved none/310", stage.Numbers("buds"), "what is typed is used after its second there too");
			stage.Keys("300", into: delay);
			stage.GoTo(lag);
			// Shorter than what rides out the phone’s hiccups: the user’s choice, until its sound runs out again.
			stage.Keys("120", into: stage.Box(phone.ListenerId, "Delay"));
			Stage.Wait(1.3);
			stage.Is("none/120 saved none/120, 120; buds 300, phone 120", $"{stage.Numbers(phone.ListenerId)}, {AppSettings.Load(AppSettings.DefaultPath).GetDevice(phone.ListenerId).LeastDelayMilliseconds}; {stage.Heard(ear)}", "a phone’s as well");
			stage.Keys("130", into: stage.Box(phone.ListenerId, "Delay"));
			stage.Press(Key.Enter);
			stage.Is("none/130 saved none/130; buds 300, phone 130", $"{stage.Numbers(phone.ListenerId)}; {stage.Heard(ear)}", "Enter in the last row, which has none below it");
			Stage.Note("- what no row can have");
			stage.Said();
			stage.Keys("9999", into: delay);
			Stage.Wait(1.3);
			stage.Is("2500, 4; none/2500 saved none/2500; Warning: A delay can be 0 to 2500 ms.", $"{delay.Text}, {delay.CaretIndex}; {stage.Numbers("buds")}; {stage.Said()}", "a delay too long: the longest, and why");
			stage.Keys("3000", into: lag);
			Stage.Wait(1.3);
			stage.Is("2000, 4; Warning: A lag can be 0 to 2000 ms.", $"{lag.Text}, {lag.CaretIndex}; {stage.Said()}", "a lag too long");
			stage.Keys("4000", into: lag);
			Stage.Wait(1.3);
			stage.Is("2000, 4; Warning: A lag can be 0 to 2000 ms.", $"{lag.Text}, {lag.CaretIndex}; {stage.Said()}", "once more, with the longest in use already");
			stage.Keys("2000", into: lag);
			Stage.Wait(1.3);
			stage.GoTo(stage.Window.AutoConfigureCheckBox);
			stage.Is("", stage.Said(), "said once");
			// The sign belongs to the players’ delay.
			stage.Keys("-352", into: lag);
			stage.GoTo(stage.Window.ConfigureButton);
			stage.Is("0; Warning: A lag can be 0 to 2000 ms.", $"{lag.Text}; {stage.Said()}", "with a minus, on leaving the box too");
			stage.Keys("2000", into: lag);
			stage.GoTo(stage.Window.ConfigureButton);
			stage.Keys("0", into: lag);
			stage.GoTo(stage.Window.ConfigureButton);
			stage.Keys("007", into: lag);
			stage.GoTo(stage.Window.ConfigureButton);
			stage.Is("7; ", $"{lag.Text}; {stage.Said()}", "the longest, the shortest and zeros before a number need no words");
			Stage.Note("- while other things happen");
			stage.Keys("352", into: lag);
			stage.Click(stage.Window.AutoConfigureCheckBox);
			stage.Click(stage.Window.ConfigureButton);
			stage.Said();
			stage.Keys("450", into: lag);
			stage.Change("source", "buds", "monitor", "dongle");
			stage.Is("450; 352/648; Configured automatically. Video players need -1025 ms. VLC: -1025 ms. MPC-HC: -1025 ms.", $"{lag.Text}; {stage.Numbers("buds").Split(' ')[0]}; {stage.Said()}", "a slower device connects while the user types: what is typed stays");
			stage.Is("-1025 red", stage.Boxes().Split(',')[0], "the delay’s box has the new delay");
			Stage.Wait(1.3);
			stage.Is("450/550 saved 450/550", stage.Numbers("buds"), "and what is typed is used after its second");
			stage.Is("", stage.Said(), "with nothing to configure");
			stage.Keys("1200", into: lag);
			Stage.Wait(1.3);
			stage.Is("Configured automatically. Video players need -1225 ms. VLC: -1225 ms. MPC-HC: -1225 ms.", stage.Said(), "with Auto configure, a lag typed is enough");
			Empty(lag);
			stage.Is("-1225 red; ", $"{stage.Boxes().Split(',')[0]}; {stage.Said()}", "emptied: nothing is configured without the device");
			stage.GoTo(stage.Window.ConfigureButton);
			stage.Is("Configured automatically. Video players need -1025 ms. VLC: -1025 ms. MPC-HC: -1025 ms.", stage.Said(), "left empty, it is");
			stage.Keys("1200", into: lag);
			stage.Press(Key.Enter);
			stage.Said();
			stage.Keys("35", into: lag);
			stage.Change("source", "monitor", "dongle");
			Stage.Wait(1.3);
			stage.Is("", stage.Said(), "the device leaves while the user types: nothing happens");
			stage.Change("source", "buds", "monitor", "dongle");
			stage.Is("1200/0 saved 1200/0", stage.Numbers("buds"), "back, it has the lag it had");
			var last = stage.Box(phone.ListenerId, "Delay");
			stage.Keys("140", into: last);
			stage.Change("source", "buds", "monitor");
			stage.Change("source", "buds", "monitor", "dongle");
			stage.Is("140, True; none/130", $"{last.Text}, {last.IsKeyboardFocused}; {stage.Numbers(phone.ListenerId).Split(' ')[0]}", "a row above leaves and comes back while the user types: what is typed stays, and the keyboard too");
			Stage.Wait(1.3);
			stage.Is("none/140 saved none/140", stage.Numbers(phone.ListenerId), "and is used in its own row");
			Stage.Note("- closing");
			stage.Keys("360", into: stage.Box("buds", "Lag"));
			stage.Close();
			stage.Is("360", AppSettings.Load(AppSettings.DefaultPath).GetDevice("buds").LagMilliseconds?.ToString() ?? "none", "closed at once: it is saved");

			// With Backspace, then longer than the wait for the next key.
			static void Empty(TextBox box)
			{
				Keyboard.Focus(box);
				while (box.Text.Length > 0)
				{
					box.Text = box.Text.Substring(0, box.Text.Length - 1);
					Stage.Pump();
				}
				Stage.Wait(1.3);
			}
		}
		// The first lag of all gives the first delay: not its first digit.
		using (var stage = new Stage(Folder, prepare: s => { s.GetDevice("source").Silent = true; Target(s, "buds", null); }))
		{
			stage.Open("source", "buds", "monitor");
			stage.Is("none saved none; source 0/empty none, buds 0/empty none", $"{stage.Used()}; {stage.Rows()}", "nothing has a lag yet");
			stage.Keys("352", into: stage.Box("buds", "Lag"));
			Stage.Wait(1.3);
			stage.Is("-377 saved -377; -377 green", $"{stage.Used()}; {stage.Boxes().Split(',')[0]}", "the first lag, typed: the delay goes with all of it");
		}
	}

	/// <summary>What a letter presses, where the typing goes on, and what a screen reader ticks.</summary>
	internal static void TheKeyboard()
	{
		using var stage = new Stage(Folder, prepare: Users);
		stage.Open("source", "buds", "monitor");
		stage.GoTo(stage.Cell("buds", "Device"));
		Stage.Letter("c");
		stage.Is("0", $"{stage.Vlc.Writes}", "C in the list: CONFIGURE is not pressed");
		Stage.Letter("c", alt: true);
		stage.Is("1", $"{stage.Vlc.Writes}", "Alt+C presses it");
		stage.GoTo(stage.Window.DelayBasisBox);
		foreach (var letter in "based on a")
			Stage.Letter(letter.ToString());
		stage.Is("based on a fixed delay", stage.Basis, "letters still choose in a drop-down");

		// The key on the Devices tab, as dots and as text.
		var panel = stage.Window.NetworkPanel;
		var key = stage.Hub.AccessKey;
		stage.Call("ShowNetwork");
		stage.GoTo(panel.KeyPasswordBox);
		stage.Use(panel.ShowKeyButton);
		Stage.Letter("x");
		stage.Is(key + "x", panel.KeyBox.Text, "‘Show’, with nothing typed yet: the typing goes on in the text");
		stage.Use(panel.ShowKeyButton);
		Stage.Letter("y");
		stage.Is(key + "xy", panel.KeyPasswordBox.Password, "‘Hide’: it goes on in the dots, after the last one");
		Keyboard.ClearFocus();
		stage.Call("ShowNetwork");
		stage.Is(key + "xy", panel.KeyPasswordBox.Password, "a key half typed stays while the user is in another program");
		stage.GoTo(panel.KeyPasswordBox);
		stage.Press(Key.Escape);
		stage.Is(key, panel.KeyPasswordBox.Password, "Escape puts the key back");
		stage.GoTo(panel.HttpsCheckBox);
		stage.Use(panel.ShowKeyButton);
		stage.Holds(panel.HttpsCheckBox.IsKeyboardFocused, "‘Show’ while the keyboard is elsewhere: it stays there");

		stage.Tab("Log");
		var log = stage.Window.LogPanel;
		stage.GoTo(log.LogBox);
		Stage.Letter("k");
		stage.Holds(stage.Settings.KeepLog, "K in the log: it is still kept");
		Stage.Letter("k", alt: true);
		stage.Holds(!stage.Settings.KeepLog && !AppSettings.Load(AppSettings.DefaultPath).KeepLog, "Alt+K: no longer, and that is saved");
		Stage.Toggle(log.KeepCheckBox);
		Stage.Toggle(log.SaveCheckBox);
		var saved = AppSettings.Load(AppSettings.DefaultPath);
		stage.Holds(saved.KeepLog && saved.SaveLog, "ticked by a screen reader: kept and saved to files, and that is saved");

		// The lag window, where the letter S would save the slider’s lag.
		var windows = new FakeWindows { Connected = { "microphone" }, Effects = { ["microphone"] = true } };
		var measure = new MeasureWindow(stage.Row("buds"), _ => throw new InvalidOperationException("Nothing plays here."),
			() => new[] { new RecordingDevice("microphone", "Microphone", null, true) },
			new DefaultDevices(stage.Settings, windows, () => { }), stage.Settings) { Owner = stage.Window, ShowInTaskbar = false };
		var (stayed, measures) = (false, false);
		measure.Dispatcher.BeginInvoke(new Action(() =>
		{
			Keyboard.Focus(measure.LagSlider);
			Stage.Letter("s");
			stayed = measure.IsVisible;
			Keyboard.Focus(measure.ChirpCountBox);
			measure.ChirpCountBox.Text = "7";
			stage.Press(Key.Enter, measure);
			// Nothing is recorded: Windows knows no such microphone.
			measures = measure.IsVisible && stage.Settings.ChirpCount == 7;
			Stage.PumpUntil(() => measure.MeasureButton.IsEnabled, "the measurement to end");
			Stage.Letter("s", alt: true);
			// Were it still open, the test would wait for ever.
			if (measure.IsVisible)
				measure.Close();
		}), DispatcherPriority.ApplicationIdle);
		var isSaved = measure.ShowDialog();
		stage.Holds(stayed, "S in the lag window: it stays open");
		stage.Holds(measures, "Enter in the box of the chirps: it measures with them, and stays open");
		stage.Holds(isSaved == true, "Alt+S saves the lag");
	}

	/// <summary>A source that someone hears: nothing can delay it, so a delay longer than its lag leaves it early.</summary>
	internal static void HeardSource()
	{
		// The source is heard, and the slowest: nothing has to take its place.
		using var stage = new Stage(Folder, prepare: s => { Target(s, "source", 500); Target(s, "buds", 352); });
		stage.Open("source", "buds", "monitor");
		stage.Is("source 0/0 green, buds 123/0 green", stage.Rows(), "the largest lag is the source’s");
		stage.Is("-500 green, -598 red, -598 red, empty none", stage.Boxes(), "and the players are red");
		stage.Said();
		stage.Type("-598");
		stage.Press(Key.Enter);
		stage.Is("source 0/-98 red, buds 221/0 green", stage.Rows(), "typed, a longer one puts the source out of sync");
		const string early = "Warning: ‘Headphones (Wired USB Audio Adapter)’ is heard 98 ms before the picture: nothing can delay the source. Choose ‘Source (∅)’ if nobody hears it.";
		stage.Is(early, stage.Said(), "and the window says why, at once");
		stage.Click(stage.Window.ConfigureButton);
		stage.Is(early, stage.Said(), "CONFIGURE keeps it: the players have it already");
		stage.Choose(isFixed: false);
		stage.Is("source 0/0 green, buds 123/0 green", stage.Rows(), "back to the largest lag: in sync at once");
		stage.Is("-500 green, -598 red, -598 red, empty none", stage.Boxes(), "the players are still to set");
		stage.Is("", stage.Said(), "and nothing is said");
		stage.Click(stage.Window.ConfigureButton);
		stage.Is("VLC: -500 ms. MPC-HC: -500 ms.", stage.Said(), "CONFIGURE sets them");
		// The same row, silent: the user’s own choice, which Auto configure leaves alone.
		stage.Row("source").Status = DeviceStatus.Silent;
		stage.Is("source 0/empty none, buds 123/0 green", stage.Rows(), "silent: nobody hears it");
		stage.Type("-2000");
		stage.Press(Key.Enter);
		stage.Is("source 0/empty none, buds 1623/0 green", stage.Rows(), "now -2000 works");
		// A device goes while a number is typed: the sound keeps the delay in use until the number is used.
		stage.Type("-1000");
		stage.Change("source", "buds");
		stage.Is("source 0/empty none, buds 623/0 green; buds 1623", $"{stage.Rows()}; {stage.Heard()}",
			"the list shows the number typed, and the sound waits");
		stage.Press(Key.Enter);
		stage.Is("buds 623", stage.Heard(), "used, it is heard");
	}

	/// <summary>
	/// Auto configure makes another device the source only once no player is open, though none needs another delay: someone may
	/// be watching, and the new source would take the sound away. The check cannot let it go on: it never chooses a source.
	/// </summary>
	internal static void SourceSwitch()
	{
		using var stage = new Stage(Folder, vlc: -2000, mpc: -2000, prepare: s =>
		{
			(s.PlayerDelay, s.PlayerDelayFixed, s.AutoConfigure) = (-2000, true, true);
			Target(s, "source", 100);
			Target(s, "slow", 2000);
		});
		stage.Vlc.Open = true;
		stage.Open("source", "slow");
		stage.Is("‘Auto configure’ waits until you close VLC.", stage.Said().Split(new[] { " | " }, StringSplitOptions.None).Last(),
			"the slowest would put all in sync as the source, and VLC is open");
		stage.Is("source 0/-1900 red, slow 0/+25 green", stage.Rows(), "nothing changes meanwhile");
		stage.Is("0, 0", $"{stage.Vlc.Writes}, {stage.Mpc.Writes}", "no player was written to");
		stage.Use(stage.Window.AutoConfigureCheckBox);
	}

	/// <summary>The user’s own delay, fixed: set in the players as it is, with either kind of source; what it leaves out of sync is red, and said.</summary>
	internal static void FixedDelay()
	{
		var phone = new Device();
		Stage.Note("- by the buttons");
		using (var stage = new Stage(Folder, prepare: s => { Target(s, "source", 500); Target(s, "buds", 352); Target(s, phone.ListenerId, 600); Target(s, "slow", 700); }))
		{
			stage.Open("source", "buds", "monitor");
			stage.Is("based on the largest lag", stage.Basis, "at first");
			stage.Is("Recommended source: ‘Headphones (Wired USB Audio Adapter)’. It is the source.", Recommended(stage), "the source is the slowest");
			stage.Said();
			// A longer delay, with a source that is heard.
			stage.Type("-2000");
			stage.Press(Key.Enter);
			stage.Is("Warning: " + Early(1500), stage.Said(), "-2000 typed: why the source is red");
			stage.Is("based on a fixed delay", stage.Basis, "fixed by typing it");
			stage.Is("source 0/-1500 red, buds 1623/0 green", stage.Rows(), "the source is early, the copy is lined up");
			stage.Is("-2000 red, -598 red, -598 red, empty none", stage.Boxes(), "the delay is red");
			stage.Is("none", Recommended(stage), "no other source would do better");
			stage.Is("-2000 fixed saved -2000 fixed", stage.Used(), "saved");
			stage.Call("LogChanges");
			stage.Holds(stage.Said().Contains("Audio delay for video players: -2000 ms, fixed"), "the log says that it is fixed");
			stage.Click(stage.Window.ConfigureButton);
			stage.Is("Warning: VLC: -2000 ms. MPC-HC: -2000 ms. " + Early(1500), stage.Said(), "CONFIGURE keeps it, sets the players, and says what stays red");
			stage.Is("-2000 red, -2000 red, -2000 red, empty none", stage.Boxes(), "the players have it");
			stage.Click(stage.Window.ConfigureButton);
			stage.Is("Warning: " + Early(1500), stage.Said(), "CONFIGURE again: nothing more to do");
			// Longer than there is: both things are said.
			stage.Type("-3000");
			stage.Press(Key.Enter);
			stage.Is("Warning: The longest delay is -2500 ms: Audio Mirror can hold the sound back no longer. " + Early(2000), stage.Said(), "-3000 typed: both warnings");
			stage.Type("-2000");
			stage.Press(Key.Enter);
			stage.Said();
			// A source that nobody hears.
			stage.Row("source").Status = DeviceStatus.Silent;
			stage.Is("source 0/empty none, buds 1623/0 green", stage.Rows(), "Source (∅): in sync");
			stage.Is("-2000 yellow, -2000 yellow, -2000 yellow, empty none", stage.Boxes(), "longer than needed");
			stage.Click(stage.Window.ConfigureButton);
			stage.Is("Everything is in sync already.", stage.Said(), "CONFIGURE");
			// What a fixed delay is for: a new listener with 600 ms, while everybody watches.
			(stage.Vlc.Open, stage.Mpc.Open) = (true, true);
			using (stage.Join(phone))
			{
				stage.Is("source 0/empty none, buds 1623/0 green, phone 1400/0 green", stage.Rows(), "a phone with 600 ms joins while the players are open");
				stage.Is("-2000 yellow, -2000 yellow, -2000 yellow, empty none", stage.Boxes(), "no player needs a change");
				stage.Said();
				stage.Click(stage.Window.ConfigureButton);
				stage.Is("Everything is in sync already.", stage.Said(), "no player has to be closed");
				stage.Is("1, 1", $"{stage.Vlc.Writes}, {stage.Mpc.Writes}", "each player was written to once");
			}
			Stage.PumpUntil(() => stage.Items.All(i => !i.IsListener || i.IsAway), "the phone to leave");
			(stage.Vlc.Open, stage.Mpc.Open) = (false, false);
			// Another one, fixed all the same, and too short for a device.
			stage.Change("source", "buds", "slow", "monitor");
			stage.Said();
			stage.Type("-500");
			stage.Press(Key.Enter);
			stage.Is("Warning: Too slow for the fixed delay: ‘Headphones (Old Bluetooth)’. It would have to be -725 ms.", stage.Said(), "-500 typed, too short for one of them");
			stage.Is("source 0/empty none, buds 123/0 green, slow 0/+225 red", stage.Rows(), "that one is as near as it can be, and red");
			stage.Is("-500 red, -2000 red, -2000 red, empty none", stage.Boxes(), "the delay is red");
			stage.Click(stage.Window.ConfigureButton);
			stage.Is("Warning: VLC: -500 ms. MPC-HC: -500 ms. Too slow for the fixed delay: ‘Headphones (Old Bluetooth)’. It would have to be -725 ms.", stage.Said(), "CONFIGURE keeps it");
			stage.Mpc.Delay = -510;
			stage.Click(stage.Window.ConfigureButton);
			stage.Is("Warning: MPC-HC: -500 ms. Too slow for the fixed delay: ‘Headphones (Old Bluetooth)’. It would have to be -725 ms.", stage.Said(), "a player 10 ms off gets the same too");
			// The largest lag’s, and then that one fixed: it stays from then on.
			stage.Choose(isFixed: false);
			stage.Is("-725 green, -500 red, -500 red, empty none", stage.Boxes(), "the largest lag chosen: the shortest that works");
			stage.Is(", -725 saved -725", $"{stage.Said()}, {stage.Used()}", "not fixed");
			stage.Choose(isFixed: true);
			stage.Is(", -725 fixed saved -725 fixed", $"{stage.Said()}, {stage.Used()}", "the one in use is fixed by the drop-down");
			stage.Change("source", "buds", "monitor");
			stage.Click(stage.Window.ConfigureButton);
			stage.Is("VLC: -725 ms. MPC-HC: -725 ms.", stage.Said(), "fixed at that, though the slow one is gone");
			stage.Is("-725 yellow, -725 yellow, -725 yellow, empty none", stage.Boxes(), "longer than needed");
			stage.Click(stage.Window.ConfigureButton);
			stage.Is("Everything is in sync already.", stage.Said(), "CONFIGURE keeps a fixed one");
			stage.Vlc.Open = true;
			stage.Click(stage.Window.ConfigureButton);
			stage.Is("Everything is in sync already.", stage.Said(), "also while VLC is open");
			stage.Vlc.Open = false;
			// No longer fixed.
			stage.Choose(isFixed: false);
			stage.Is(", -377 saved -377", $"{stage.Said()}, {stage.Used()}", "the largest lag chosen: the shortest at once");
			stage.Is("source 0/empty none, buds 0/0 green", stage.Rows(), "the devices go with it");
			stage.Is("-377 green, -725 red, -725 red, empty none", stage.Boxes(), "the players are still to set");
			stage.Click(stage.Window.ConfigureButton);
			stage.Is("VLC: -377 ms. MPC-HC: -377 ms.", stage.Said(), "CONFIGURE sets them");
			stage.Is("-377 green, -377 green, -377 green, empty none", stage.Boxes(), "all green");
			// A device that left since: ticking Auto configure shortens nothing.
			stage.Change("source", "buds", "slow", "monitor");
			stage.Click(stage.Window.ConfigureButton);
			stage.Change("source", "buds", "monitor");
			stage.Said();
			stage.Use(stage.Window.AutoConfigureCheckBox);
			stage.Is(", -725 yellow, -725 yellow, -725 yellow, empty none", $"{stage.Said()}, {stage.Boxes()}", "all in sync: Auto configure shortens nothing by itself");
		}
		Stage.Note("- by Auto configure");
		using (var stage = new Stage(Folder, prepare: s =>
		{
			Target(s, "source", 500);
			Target(s, "buds", 352);
			Target(s, "slow", 700);
			s.AutoConfigure = true;
		}))
		{
			stage.Open("source", "buds", "monitor");
			stage.Holds(stage.Said().EndsWith("Configured automatically. VLC: -500 ms. MPC-HC: -500 ms."), "the delay that suits both, at the start");
			// The delay is typed, and a click on the drop-down takes the keyboard from its box first.
			stage.Type("-2000");
			Keyboard.Focus(stage.Window.DelayBasisBox);
			stage.Is("Warning: " + Early(1500) + " | Warning: Configured automatically. VLC: -2000 ms. MPC-HC: -2000 ms. " + Early(1500), stage.Said(), "typed: the players get it");
			stage.Is("-2000 red, -2000 red, -2000 red, empty none", stage.Boxes(), "as it is");
			stage.Is("based on a fixed delay", stage.Basis, "and it is fixed");
			stage.Choose(isFixed: true);
			stage.Is("", stage.Said(), "chosen in the drop-down again: nothing more");
			// A slower device, while everybody watches.
			(stage.Vlc.Open, stage.Mpc.Open) = (true, true);
			stage.Change("source", "buds", "slow", "monitor");
			stage.Is("source 0/-1500 red, buds 1623/0 green, slow 1275/0 green", stage.Rows(), "a slower device fits in");
			stage.Is("", stage.Said(), "without a word, and no player has to be closed");
			stage.Row("slow").LagMilliseconds = 1200;
			stage.Is("source 0/-1500 red, buds 1623/0 green, slow 775/0 green", stage.Rows(), "its lag, measured again, changes it alone");
			stage.Row("slow").LagMilliseconds = 700;
			stage.Is(", -2000 fixed saved -2000 fixed", $"{stage.Said()}, {stage.Used()}", "nothing to say, and the fixed delay stays");
			stage.Change("source", "buds", "monitor");
			// Another fixed delay while they are open.
			stage.Type("-1500");
			stage.Press(Key.Enter);
			stage.Is("Warning: " + Early(1000) + " | ‘Auto configure’ waits until you close VLC and MPC-HC.", stage.Said(), "another delay typed while the players are open");
			(stage.Vlc.Open, stage.Mpc.Open) = (false, false);
			stage.Call("WatchAwaitedPlayers");
			stage.Is("Warning: Configured automatically. VLC: -1500 ms. MPC-HC: -1500 ms. " + Early(1000), stage.Said(), "closed, they get it");
			stage.Is("2, 2", $"{stage.Vlc.Writes - 1}, {stage.Mpc.Writes - 1}", "written to once for each fixed delay");
			stage.Choose(isFixed: false);
			stage.Is("Configured automatically. VLC: -500 ms. MPC-HC: -500 ms.", stage.Said(), "the largest lag chosen: the players get its delay");
			Keyboard.Focus(stage.Window.DelayBasisBox);
			Keyboard.Focus(stage.Window.ConfigureButton);
			stage.Is("", stage.Said(), "past the drop-down: nothing to do");
			// With nothing red, players a little off get the same too.
			stage.Row("source").Status = DeviceStatus.Silent;
			stage.Type("-1800");
			stage.Press(Key.Enter);
			stage.Said();
			stage.Type("-1810");
			stage.Press(Key.Enter);
			stage.Is("Configured automatically. VLC: -1810 ms. MPC-HC: -1810 ms.", stage.Said(), "10 ms more, with nothing red: the players get it too");
			stage.Choose(isFixed: false);
			stage.Is("Configured automatically. VLC: -377 ms. MPC-HC: -377 ms.", stage.Said(), "the largest lag chosen: the delay gets shorter");
			stage.Is("source 0/empty none, buds 0/0 green", stage.Rows(), "all in sync");
			// The same while VLC is open: the user’s own choice counts at once, and the player gets it once it is closed.
			stage.Type("-1500");
			stage.Press(Key.Enter);
			stage.Said();
			stage.Vlc.Open = true;
			stage.Choose(isFixed: false);
			stage.Is("‘Auto configure’ waits until you close VLC.", stage.Said(), "chosen while VLC is open");
			stage.Is("-377 green, -1500 red, -1500 red, empty none", stage.Boxes(), "the delay is the largest lag’s at once");
			stage.Vlc.Open = false;
			stage.Call("WatchAwaitedPlayers");
			stage.Is("Configured automatically. VLC: -377 ms. MPC-HC: -377 ms.", stage.Said(), "closed: the players get it");
			// Another choice while it waits.
			stage.Type("-1500");
			stage.Press(Key.Enter);
			stage.Said();
			stage.Vlc.Open = true;
			stage.Choose(isFixed: false);
			stage.Said();
			stage.Type("-1500");
			stage.Press(Key.Enter);
			stage.Vlc.Open = false;
			stage.Call("WatchAwaitedPlayers");
			stage.Is(", -1500 yellow, -1500 yellow, -1500 yellow, empty none", $"{stage.Said()}, {stage.Boxes()}", "typed again before it is closed: the players have it already");
			// Without Auto configure, the players wait for CONFIGURE.
			stage.Use(stage.Window.AutoConfigureCheckBox);
			stage.Choose(isFixed: false);
			stage.Is(", -377 green, -1500 red, -1500 red, empty none", $"{stage.Said()}, {stage.Boxes()}", "Auto configure off: the choice sets no player");
			stage.Use(stage.Window.AutoConfigureCheckBox);
			stage.Is("Configured automatically. VLC: -377 ms. MPC-HC: -377 ms.", stage.Said(), "ticked again: it starts with what is red");
			// A longer delay that a device brings stays when the device leaves, until a lag is saved.
			stage.Change("source", "buds", "slow", "monitor");
			stage.Is("Configured automatically. Video players need -725 ms. VLC: -725 ms. MPC-HC: -725 ms.", stage.Said(), "a slower device connects");
			stage.Change("source", "buds", "monitor");
			stage.Is(", -725 yellow, -725 yellow, -725 yellow, empty none", $"{stage.Said()}, {stage.Boxes()}", "it left: nothing gets shorter by itself");
			stage.Row("buds").LagMilliseconds = 340;
			stage.Is("Configured automatically. Video players need -365 ms. VLC: -365 ms. MPC-HC: -365 ms.", stage.Said(), "a lag saved: as CONFIGURE does");
		}
		Stage.Note("- before anything is measured");
		using (var stage = new Stage(Folder, 0, 0, null, s => { s.GetDevice("source"); s.GetDevice("buds").Enabled = true; }))
		{
			const string measure = "Still to measure: ‘Headphones (Wired USB Audio Adapter)’, ‘Headphones (Bluetooth Earbuds 2)’.";
			stage.Open("source", "buds", "monitor");
			stage.Said();
			stage.Choose(isFixed: true);
			stage.Is("", stage.Said(), "fixed with no delay yet");
			stage.Type("-20");
			stage.Row("buds").LagMilliseconds = 352;
			stage.Is("-20", stage.Window.PlayerDelayBox.Text, "the first lag while a number is typed: the number stays");
			stage.Press(Key.Escape);
			stage.Is("-377 fixed saved -377 fixed; -377; buds 0", $"{stage.Used()}; {stage.Window.PlayerDelayBox.Text}; {stage.Heard()}", "taken back: the lag’s own delay is there");
			stage.Row("buds").LagMilliseconds = null;
			stage.Said();
			stage.Type("-2000");
			stage.Is("-2000 none, 0 none, 0 none, empty none", stage.Boxes(), "typed while nothing has a lag: nobody knows how good it is");
			stage.Click(stage.Window.ConfigureButton);
			stage.Is("Warning: " + measure + " | Warning: VLC: -2000 ms. MPC-HC: -2000 ms. " + measure, stage.Said(), "the players can have it already");
			stage.Row("buds").LagMilliseconds = 352;
			stage.Is("source 0/empty red, buds 1623/0 green", stage.Rows(), "measured, a device is lined up with it at once");
			stage.Row("source").LagMilliseconds = 40;
			stage.Is("source 0/-1960 red, buds 1623/0 green", stage.Rows(), "and so is the source known to be early");
			stage.Is("-2000 red, -2000 red, -2000 red, empty none", stage.Boxes(), "the delay stays");
		}
		Stage.Note("- while no device with a lag is there");
		using (var stage = new Stage(Folder, prepare: s => { Users(s); (s.PlayerDelay, s.PlayerDelayFixed) = (-1500, true); }))
		{
			stage.Open("source", "monitor");
			stage.Is("based on a fixed delay: -1500 none", $"{stage.Basis}: {stage.Boxes().Split(',')[0]}", "the headphones are off");
			stage.Choose(isFixed: false);
			stage.Is("based on the largest lag: empty none, -598 none, -598 none, empty none", $"{stage.Basis}: {stage.Boxes()}", "the largest lag chosen: there is none, so there is no delay");
			stage.Change("source", "buds", "monitor");
			stage.Is("based on the largest lag: -377 green, -598 red, -598 red, empty none", $"{stage.Basis}: {stage.Boxes()}", "the headphones connect: their lag is the largest");
			stage.Is("-377 saved -377; buds 0", $"{stage.Used()}; {stage.Heard()}", "used and saved");
		}
		Stage.Note("- a source too fast, and a device too slow");
		using (var stage = new Stage(Folder, prepare: s => { Target(s, "source", 40); Target(s, "buds", 352); Target(s, "slow", 700); }))
		{
			stage.Open("source", "buds", "slow", "monitor");
			stage.Holds(Recommended(stage).StartsWith("Recommended source: ‘Headphones (Old Bluetooth)’, the slowest playing device."), "the largest lag: the slowest one");
			stage.Choose(isFixed: true);
			stage.Is("Recommended source: ‘Headphones (Old Bluetooth)’. With it as the source, fewer devices are out of sync.", Recommended(stage), "the same delay fixed: why, in other words");
			stage.Type("-377");
			stage.Is("Recommended source: ‘Headphones (Bluetooth Earbuds 2)’. With it as the source, fewer devices are out of sync.", Recommended(stage),
				"already while it is typed: one that the delay suits");
			stage.Press(Key.Enter);
			stage.Is("source 0/-337 red, buds 0/0 green, slow 0/+348 red", stage.Rows(), "-377: one too early, one too late");
			stage.Is("Recommended source: ‘Headphones (Bluetooth Earbuds 2)’. With it as the source, fewer devices are out of sync.", Recommended(stage),
				"fixed: the same");
		}

		static string Early(int milliseconds) => $"‘Headphones (Wired USB Audio Adapter)’ is heard {milliseconds} ms before the picture: nothing can delay the source. Choose ‘Source (∅)’ if nobody hears it.";
		static string Recommended(Stage stage) => stage.Window.RecommendedSourceLabel.IsVisible ? stage.Window.RecommendedSourceText.Text : "none";
	}

	/// <summary>Devices without a lag: nothing is red until one has had a lag, and then those without one are.</summary>
	internal static void NotMeasured()
	{
		using (var stage = new Stage(Folder, null, null, null, s => { s.GetDevice("source"); s.GetDevice("buds").Enabled = true; }))
		{
			stage.Open("source", "buds", "monitor");
			stage.Is("source 0/empty none, buds 0/empty none", stage.Rows(), "no lag known at all: nothing is red");
			stage.Is("empty none, empty none, empty none, empty none", stage.Boxes(), "no delay yet, and no player");
			stage.Said();
			stage.Click(stage.Window.ConfigureButton);
			stage.Is("Warning: Measure the lag of each playing device first, or type it: Audio Mirror lines the devices up by their lags.", stage.Said(), "CONFIGURE");
			stage.Type("");
			stage.Press(Key.Enter);
			stage.Is("Warning: Type the delay in milliseconds, such as -180, or choose ‘based on the largest lag’.", stage.Said(), "Enter in the empty box");
		}
		using (var stage = new Stage(Folder, prepare: Users))
		{
			stage.Settings.GetDevice("slow").Enabled = true;
			stage.Open("source", "buds", "slow", "monitor");
			stage.Is("source 0/empty none, buds 221/0 green, slow 0/empty red", stage.Rows(), "the one without a lag is red and empty");
			stage.Is("-598 red, -598 red, -598 red, empty none", stage.Boxes(), "red: something plays that is not measured");
			stage.Said();
			stage.Vlc.Open = true;
			stage.Click(stage.Window.ConfigureButton);
			stage.Is("Warning: Video players need -377 ms. VLC is open: close it and try again. MPC-HC: -377 ms. Still to measure: ‘Headphones (Old Bluetooth)’.",
				stage.Said(), "CONFIGURE while VLC is open: the shortest, by the lags known, and what is left to do");
			stage.Vlc.Open = false;
			stage.Click(stage.Window.ConfigureButton);
			stage.Is("Warning: VLC: -377 ms. Still to measure: ‘Headphones (Old Bluetooth)’.", stage.Said(), "closed");
			stage.Row("slow").LagMilliseconds = 200;
			stage.Is("source 0/empty none, buds 0/0 green, slow 152/0 green", stage.Rows(), "measured, it is lined up without CONFIGURE");
			stage.Is("", stage.Said(), "with nothing to say");
			stage.Row("slow").LagMilliseconds = null;
			stage.Is("source 0/empty none, buds 0/0 green, slow 152/empty red", stage.Rows(), "cleared, it is red again");
		}
	}

	/// <summary>When devices come and go, the rows of the others stay the very same ones, with the selection.</summary>
	internal static void RowsStay()
	{
		var phone = new Device();
		using var stage = new Stage(Folder, prepare: s => { Users(s); Target(s, phone.ListenerId, 448); Target(s, "slow", 700, enabled: false); });
		stage.Open("source", "buds", "monitor");
		using var ear = stage.Join(phone);
		var rows = stage.Items.ToList();
		var grid = stage.Window.DevicesGrid;
		grid.SelectedItem = stage.Row("buds");
		stage.Change("source", "buds", "slow", "monitor");
		stage.Is("source, buds, slow, monitor, phone", Order(), "a new device takes its place, the phone stays last");
		stage.Holds(rows.All(r => stage.Items.Contains(r)), "every other row is the same one");
		stage.Holds(ReferenceEquals(grid.SelectedItem, rows[1]), "the selected row stays selected");
		stage.Change("monitor", "slow", "buds", "source");
		stage.Is("monitor, slow, buds, source, phone", Order(), "in Windows’ order");
		stage.Holds(rows.All(r => stage.Items.Contains(r)), "still the same rows");
		stage.Change("source", "monitor");
		stage.Is("source, monitor, phone", Order(), "two left");
		stage.Holds(Handlers(rows[1]) == 0, "a row that left is let go");
		stage.Change("source", "buds", "monitor");
		stage.Holds(!ReferenceEquals(stage.Row("buds"), rows[1]), "back, it has a new row");
		stage.Is("", string.Join(", ", stage.Items.Where(i => Handlers(i) != 1).Select(i => $"{i.Name} {Handlers(i)}")), "each row is listened to once");
		// The same devices again, as when only a name’s order changed: nothing is written twice.
		stage.Row("buds").DelayMilliseconds = 221;
		stage.Is("221", stage.Settings.GetDevice("buds").DelayMilliseconds.ToString(), "its delay");
		stage.Change("source", "buds", "monitor");
		stage.Is("source 0/empty none, buds 221/0 green, phone 150/0 green", stage.Rows(), "the same list again changes nothing");

		string Order() => string.Join(", ", stage.Items.Select(i => i.IsListener ? "phone" : i.DeviceId));
		static int Handlers(DeviceItem row) => ((Delegate?)typeof(DeviceItem).GetField("PropertyChanged", Stage.Any)!.GetValue(row))?.GetInvocationList()
			.Count(h => h.Target is MainWindow) ?? 0;
	}

	/// <summary>A phone whose network holds its sound up gets a longer delay, and after a calm time a shorter one when it comes back.</summary>
	internal static void Hiccups()
	{
		var phone = new Device();
		using (var stage = new Stage(Folder, prepare: s => { Users(s); Target(s, phone.ListenerId, 448, least: 0); }))
		{
			stage.Open("source", "buds", "monitor");
			using var ear = stage.Join(phone);
			stage.Said();
			// What its network needs, as the hub says it: the row alone gets a longer delay, as far as the rest leaves room for it.
			Needs(250);
			stage.Is("source 0/empty none, buds 221/0 green, phone 250/+100 green", stage.Rows(), "it alone is later, not yet noticeably");
			stage.Is("‘Android (Chrome)’ kept running out of sound: its delay is now at least 250 ms.", stage.Said(), "it says so");
			Needs(300);
			stage.Is("source 0/empty none, buds 221/0 green, phone 300/+150 red", stage.Rows(), "now noticeably: it alone is red");
			stage.Said();
			stage.Click(stage.Window.ConfigureButton);
			stage.Is("Video players need -748 ms. VLC: -748 ms. MPC-HC: -748 ms.", stage.Said(), "CONFIGURE makes room for it");
			stage.Is("source 0/empty none, buds 371/0 green, phone 300/0 green", stage.Rows(), "all in sync");

			void Needs(int milliseconds)
			{
				stage.Call("LengthenDelays", new object[] { new[] { new TargetStatus { DeviceId = phone.ListenerId, LeastDelayMilliseconds = milliseconds } } });
				Stage.Pump();
			}
		}
		using (var stage = new Stage(Folder, prepare: s =>
		{
			Users(s);
			Target(s, phone.ListenerId, null, least: 150);
			s.GetDevice(phone.ListenerId).DelayMilliseconds = 150;
		}))
		{
			stage.Open("source", "buds", "monitor");
			using var ear = stage.Join(phone);
			stage.Is("buds 221, phone 150", stage.Heard(ear), "a phone without a lag has the delay it was given");
			stage.Row(phone.ListenerId).DelayMilliseconds = 100;
			var saved = AppSettings.Load(AppSettings.DefaultPath).GetDevice(phone.ListenerId);
			stage.Is("100, 100; buds 221, phone 100", $"{saved.DelayMilliseconds}, {saved.LeastDelayMilliseconds}; {stage.Heard(ear)}", "a shorter one typed in its row: saved, also as the least it can have");
		}
		foreach (var closes in new[] { false, true })
		{
			using var stage = new Stage(Folder, prepare: s => { Users(s); Target(s, phone.ListenerId, 448, least: 150); });
			stage.Open("source", "buds", "monitor");
			using var ear = stage.Join(phone);
			// Its network has been calm for ten minutes of reports, one a second.
			var hiccups = (HiccupMeter)typeof(ListenerSession).GetField("_hiccups", Stage.Any)!.GetValue(stage.Hub.Connected.Single())!;
			for (var i = 0; i < 620; i++)
				hiccups.Add(20, DateTime.UtcNow);
			if (closes)
				stage.Close();
			else
				stage.Leave(ear);
			stage.Is("50", $"{AppSettings.Load(AppSettings.DefaultPath).GetDevice(phone.ListenerId).LeastDelayMilliseconds}",
				closes ? "Audio Mirror closes while it listens: it needs less next time" : "it leaves after a calm time: it needs less next time");
		}
	}

	/// <summary>The Log tab: its dot, and the log’s files.</summary>
	internal static void TheLog()
	{
		const string help = "information: Log: What happened, to help find out why something goes wrong. The dot is red after an error, until you have "
			+ "looked here or cleared the log.";
		const string refused = "Headset Earphone (BT Dongle): Enabled, lag 300 ms, delay 273 ms. Windows cannot use it now. If this lasts, reconnect it. "
			+ "Two audio adapters in one USB hub can cause this: plug one into another hub or straight into the PC.";
		var phone = new Device();
		using var stage = new Stage(Folder, prepare: s => { Users(s); Target(s, "dongle", 300); Target(s, phone.ListenerId, 448, least: 150); });
		stage.Open("source", "buds", "monitor");
		using var ear = stage.Join(phone);
		stage.Engine.Start();
		stage.Changes();
		stage.Is("grey", stage.Dot(), "nothing wrong: the dot");
		stage.MouseTo(stage.Window.LogHeader);
		stage.Is(help, stage.Panel(), "the mouse on the tab’s name");
		stage.Tell(MessageBoxImage.Warning, "Close it and try again.");
		stage.Is("grey", stage.Dot(), "a warning");

		// Plugged into the hub where Windows refuses it, and pulled out again at once.
		stage.Audio["dongle"].Error = unchecked((int)0x88890004);
		stage.Change("source", "buds", "dongle", "monitor");
		stage.See(() => stage.Row("dongle").HasProblem, "the dongle’s problem");
		stage.Keep(2);
		stage.Is("grey", stage.Dot(), "a device that fails for two seconds");
		stage.Change("source", "buds", "monitor");
		stage.Keep(6);
		stage.Is("grey", stage.Dot(), "and is unplugged");
		stage.Change("source", "buds", "dongle", "monitor");
		stage.See(() => stage.Row("dongle").HasProblem, "the dongle’s problem");
		stage.Keep(6);
		stage.Is("red", stage.Dot(), "one that keeps failing");
		stage.MouseTo(stage.Window.ConfigureButton);
		stage.MouseTo(stage.Window.LogHeader);
		stage.Is("error: Log: " + refused, stage.PanelWithoutTime(), "the mouse on the tab’s name then");
		stage.Holds(System.Windows.Automation.AutomationProperties.GetHelpText(stage.Window.LogTab).EndsWith(refused), "a screen reader gets it too");
		stage.Holds(stage.Window.LogPanel.LogBox.Text.Contains("  Error: " + refused), "the log has it, marked");
		for (var i = 0; i < 100; i++)
			stage.Tell(MessageBoxImage.Information, $"Line {i}.");
		stage.Tab("Log");
		var box = stage.Window.LogPanel.LogBox;
		stage.Holds(box.ExtentHeight > 2 * box.ViewportHeight && box.VerticalOffset + box.ViewportHeight >= box.ExtentHeight - 1, "opened, it shows the latest lines");
		stage.Is("red", stage.Dot(), "while the user looks");
		stage.Tab("Devices");
		stage.Is("grey", stage.Dot(), "once they have looked");
		stage.MouseTo(stage.Window.ConfigureButton);
		stage.MouseTo(stage.Window.LogHeader);
		stage.Is(help, stage.Panel(), "and the mouse on the tab’s name");
		stage.Keep(6);
		stage.Is("grey", stage.Dot(), "the same device goes on failing: nothing new");
		stage.Tell(MessageBoxImage.Error, "Settings not saved: the disk is full.");
		stage.Is("red", stage.Dot(), "an error told");
		stage.Use(stage.Window.LogPanel.ClearButton);
		stage.Is("grey", stage.Dot(), "cleared");
		stage.Holds(!Directory.Exists(stage.Logs), "no files so far");

		// From here on with files: the first has the heading, how things are, and all that comes.
		stage.Tell(MessageBoxImage.Information, "Before the box was ticked.");
		stage.Tab("Log");
		stage.ClickWhole(stage.Window.LogPanel.SaveCheckBox);
		stage.Keep(1);
		var day = Path.Combine(stage.Logs, $"AudioMirror_{DateTime.Today:yyyy-MM-dd}.txt");
		stage.Is(stage.Window.LogPanel.LogBox.Text + "\r\n", File.ReadAllText(day), "the day’s file is what the tab shows");
		var lines = File.ReadAllLines(day).Select(l => l.Substring(21)).ToList();
		stage.Holds(lines[0] == "Before the box was ticked." && lines[1] == LogFiles.Heading && lines.Count(l => l == LogFiles.Heading) == 1,
			"what was there, then which Audio Mirror it is");
		stage.Holds(lines.Contains("Headphones (Bluetooth Earbuds 2): Enabled, lag 352 ms, delay 221 ms") && lines.Contains("Error: " + refused)
			&& lines.Contains("Listening in browsers: on") && lines.Contains("Audio delay for video players: -598 ms"), "and how things are");
		stage.Holds(AppSettings.Load(AppSettings.DefaultPath).SaveLog, "the choice is saved");
		stage.Tell(MessageBoxImage.Information, "Later.");
		stage.Keep(1);
		stage.Is(stage.Window.LogPanel.LogBox.Text + "\r\n", File.ReadAllText(day), "and later lines");
		stage.Use(stage.Window.LogPanel.ClearButton);
		stage.Keep(0.5);
		stage.Holds(File.ReadAllText(day).EndsWith("  Later.\r\n"), "Clear leaves the file");
		stage.Tab("Devices");

		// A USB stick that is pulled out.
		var block = Path.Combine(Folder, "Stick");
		File.WriteAllText(block, "");
		stage.Settings.LogFolder = Path.Combine(block, "Logs");
		stage.Said();
		stage.Tell(MessageBoxImage.Information, "On the stick.");
		stage.Keep(1);
		var said = stage.Said();
		stage.Holds(said.Contains("On the stick.") && said.Contains("Error: The log is not saved: "), "the folder is gone: told");
		Stage.Note($"       {said}");
		stage.Is("red", stage.Dot(), "and the dot");
		stage.Keep(3);
		stage.Is("", stage.Said(), "told once");
		File.Delete(block);
		stage.Keep(11);
		stage.Is("The log is saved again.", stage.Said(), "it is back");
		var stick = File.ReadAllText(Directory.GetFiles(Path.Combine(block, "Logs")).Single());
		stage.Holds(stick.Contains("  On the stick.\r\n") && stick.Contains(LogFiles.Heading) && stick.EndsWith("  The log is saved again.\r\n"), "no line is lost");
		Directory.Delete(block, true);

		// Without a log, nothing is noted or marked.
		stage.Settings.LogFolder = null;
		stage.Tab("Log");
		stage.ClickWhole(stage.Window.LogPanel.KeepCheckBox);
		stage.Tab("Devices");
		stage.Holds(!stage.Window.LogPanel.SaveCheckBox.IsEnabled, "no log, so no files");
		var size = new FileInfo(day).Length;
		stage.Tell(MessageBoxImage.Error, "Not noted.");
		stage.Keep(1);
		stage.Is($"grey, {size}, ", $"{stage.Dot()}, {new FileInfo(day).Length}, {stage.Said()}", "with no log kept");
	}

	/// <summary>A crash, and the next starts.</summary>
	internal static void ACrash()
	{
		string name, logs;
		using (var stage = new Stage(Folder, prepare: Users))
		{
			logs = stage.Logs;
			stage.Open("source", "buds", "monitor");
			stage.Changes();
			stage.Is("grey", stage.Dot(), "no crash yet");
			stage.Files.SaveCrash(new InvalidOperationException("It broke."));
			name = Path.GetFileName(Directory.GetFiles(logs).Single());
			stage.Said();
		}
		var crash = File.ReadAllText(Path.Combine(logs, name));
		string? shown;
		using (var stage = new Stage(Folder, prepare: Users))
		{
			stage.Open("source", "buds", "monitor");
			Stage.PumpUntil(() => stage.Window.LogPanel.NewError is not null, "the crash to be shown");
			stage.Is("red", stage.Dot(), "the next start");
			var text = stage.Window.LogPanel.LogBox.Text;
			stage.Holds(text.StartsWith(crash.TrimEnd() + "\r\n\r\n") && text.Contains("  Crash: System.InvalidOperationException: It broke."), "the log up to the crash, and the error, on top");
			var told = $"Audio Mirror crashed last time: the ‘Log’ tab shows the log up to then and the error, saved as ‘{name}’.";
			stage.Holds(text.EndsWith("  Error: " + told), "what is noted since, below");
			stage.Is("error: " + told, $"{stage.Panel().Split(':')[0]}: {stage.Window.InfoPanel.BodyLabel.Text}", "the user is told above the tabs");
			stage.MouseTo(stage.Window.LogHeader);
			stage.Is("error: Log: " + told, stage.PanelWithoutTime(), "and by the dot");
			shown = AppSettings.Load(AppSettings.DefaultPath).CrashShown;
			stage.Is(name, shown ?? "", "it is noted as shown");
		}
		using (var stage = new Stage(Folder, prepare: s => { Users(s); s.CrashShown = shown; }))
		{
			stage.Open("source", "buds", "monitor");
			stage.Keep(1);
			stage.Holds(stage.Dot() == "grey" && !stage.Window.LogPanel.LogBox.Text.Contains("crash"), "the start after that: nothing of it");
		}
		using (var stage = new Stage(Folder, prepare: s => { Users(s); s.KeepLog = false; }))
		{
			stage.Open("source", "buds", "monitor");
			stage.Keep(1);
			stage.Holds(stage.Dot() == "grey" && stage.Window.LogPanel.LogBox.Text.Length == 0, "nor while no log is kept");
			stage.Files.SaveCrash(new InvalidOperationException("It broke."));
			stage.Is("1", Directory.GetFiles(logs).Length.ToString(), "and no crash is saved then");
		}
	}

	/// <summary>
	/// What a screen reader says: a name for each control the user can go to and for each row of the list, and the hover help, which
	/// only the mouse shows.
	/// </summary>
	internal static void ScreenReaders()
	{
		using var stage = new Stage(Folder, prepare: Users);
		var help = stage.Window.InfoPanel.HelpProvider;
		stage.Window.NetworkPanel.AddHelp(help);
		stage.ShowOptions();
		stage.Open("source", "buds", "monitor");
		foreach (var tab in new[] { "Devices", "Options", "Log", "Help" })
		{
			stage.Tab(tab);
			// Not the parts that a control, the list or the info panel is made of, nor a drop-down that only keeps room.
			var controls = Stage.Descendants(stage.Window).OfType<Control>().Where(c => c.TemplatedParent is null or ContentPresenter
				&& (c.Focusable || help.Controls.ContainsKey(c)) && c is not (TabControl or DataGridRow or DataGridCell or Label)
				&& !stage.Window.InfoPanel.IsAncestorOf(c) && c.Visibility != Visibility.Hidden).ToList();
			stage.Holds(controls.Count > 5, $"{tab}: {controls.Count} controls");
			stage.Is("", string.Join(", ", controls.Where(c => !HasName(c)).Select(Describe)), $"{tab}: those without a name");
		}
		stage.Is("", string.Join(", ", help.Controls.Keys.OfType<FrameworkElement>()
			.Where(c => AutomationProperties.GetHelpText(c) != help.GetHelpBody(c)).Select(Describe)), "those whose hover help it does not get");
		stage.Tab("Devices");
		stage.Is($"{Stage.Names["source"]}, {Stage.Names["buds"]}, {Stage.Names["monitor"]}", string.Join(", ", UIElementAutomationPeer
			.CreatePeerForElement(stage.Window.DevicesGrid).GetChildren().OfType<DataGridItemAutomationPeer>().Select(row => row.GetName())), "the rows");

		// A box without a name would be called by what is in it.
		static bool HasName(Control c) => AutomationProperties.GetName(c).Length > 0 || AutomationProperties.GetLabeledBy(c) is not null
			|| c is ContentControl { Content: string } or HeaderedContentControl { Header: string };

		static string Describe(FrameworkElement c) => $"{c.GetType().Name} {c.Name}";
	}

	/// <summary>
	/// The Help tab: text shows under its picture in a low window too, the shapes stay behind their texts, and a scroll is quick.
	/// </summary>
	internal static void TheHelp()
	{
		using var stage = new Stage(Folder);
		stage.Open("source", "buds", "monitor");
		var tabs = Stage.Descendants(stage.Window).OfType<TabControl>().First();
		var panel = (HelpPanel)((TabItem)tabs.Items[3]).Content;
		stage.Holds(panel.Diagram.Source is null, "its picture is not read before the tab is opened");
		tabs.SelectedIndex = 3;
		Stage.Wait(0.5);
		stage.Is("600 x 400", $"{panel.Diagram.ActualWidth:0} x {panel.Diagram.ActualHeight:0}", "the picture, smaller than on the web page");
		var shapes = Stage.Descendants(panel).OfType<TextShapes>().Single();
		var scroll = Stage.Descendants(panel).OfType<ScrollViewer>().Single();
		var document = ((FlowDocumentScrollViewer)panel.Content).Document;
		var texts = TextShapes.Marked(document.Blocks).ToList();
		stage.Is(texts.Count.ToString(), shapes.Children.Count.ToString(), "a shape for each heading, note and name");
		Check("as the tab opens");
		stage.Holds(ShowsText(), "text shows under the picture");
		var height = stage.Window.Height;
		stage.Window.Height = stage.Window.MinHeight;
		stage.Holds(ShowsText() && panel.Diagram.ActualHeight > 200, $"and in the lowest window, where it is {panel.Diagram.ActualHeight:0} high");
		stage.Window.Height = height;
		Stage.Wait(0.2);
		stage.Is("600 x 400", $"{panel.Diagram.ActualWidth:0} x {panel.Diagram.ActualHeight:0}", "the picture in the old height");
		scroll.ScrollToVerticalOffset(700);
		Check("after a scroll");
		stage.Window.Width += 300;
		Check("in a wider window");
		scroll.ScrollToEnd();
		Check("at the end");
		var clock = System.Diagnostics.Stopwatch.StartNew();
		for (var i = 0; i < 50; i++)
		{
			scroll.ScrollToVerticalOffset(i * 20);
			scroll.UpdateLayout();
		}
		// Looking up the places at each step took 5 seconds.
		stage.Holds(clock.Elapsed.TotalSeconds < 1, $"50 steps of a scroll take less than a second: {clock.ElapsedMilliseconds} ms");
		try
		{
			AppFonts.Show(new AppSettings { InterfaceFont = "Verdana", InterfaceFontSize = 13.5 }, Application.Current.Resources);
			Check("in another font");
			scroll.ScrollToTop();
			stage.Holds(ShowsText(), "text shows under the picture there too");
			foreach (var isDark in new[] { false, true })
			{
				ThemeHelper.SwitchTheme(Application.Current.Resources, isDark ? ThemeType.Dark : ThemeType.Light);
				stage.Is(isDark ? "none, #FF424242" : "#FFCCCCCC, #FFCCCCCC", $"{LineOfTabs(inHeadings: true)}, {LineOfTabs(inHeadings: false)}",
					$"{(isDark ? "dark" : "light")}: the line round the tabs in headings, and in the rest of the text");
			}
		}
		finally
		{
			AppFonts.Show(new AppSettings(), Application.Current.Resources);
			ThemeHelper.SwitchTheme(Application.Current.Resources, ThemeType.Light);
		}

		// The first heading and the line after it.
		bool ShowsText()
		{
			Stage.Wait(0.2);
			var end = document.Blocks.OfType<Paragraph>().ElementAt(1).ContentEnd.GetCharacterRect(LogicalDirection.Backward);
			return ((UIElement)scroll.Content).TranslatePoint(end.BottomLeft, scroll).Y < scroll.ViewportHeight;
		}

		// A tab’s shape alone is rounded at its top only.
		string LineOfTabs(bool inHeadings) => string.Join(" ", shapes.Children.Cast<FrameworkElement>()
			.Where((shape, i) => shape is Border { CornerRadius: { TopLeft: > 0, BottomLeft: 0 } }
				&& ((Paragraph)texts[i].Parent).FontWeight == FontWeights.Bold == inHeadings)
			.Select(shape => ((Border)((Border)shape).Child).BorderBrush?.ToString() ?? "none").Distinct());

		void Check(string when)
		{
			Stage.Wait(0.2);
			stage.Is("", string.Join(", ", texts.Where((text, i) => !IsBehind((FrameworkElement)shapes.Children[i], text))
				.Select(text => new TextRange(text.ContentStart, text.ContentEnd).Text)), $"{when}: the texts whose shape is not behind them");
		}

		bool IsBehind(FrameworkElement shape, TextElement text)
		{
			var place = Rect.Union(text.ContentStart.GetCharacterRect(LogicalDirection.Forward), text.ContentEnd.GetCharacterRect(LogicalDirection.Backward));
			var found = shape.TransformToVisual((Visual)scroll.Content).TransformBounds(new Rect(shape.RenderSize));
			var padding = text is Paragraph paragraph ? paragraph.Padding : default;
			// Shapes have whole pixels, texts do not. A check box can be taller than its line.
			return Math.Abs(found.Left + padding.Left - place.Left) <= 1 && Math.Abs(found.Top + found.Bottom - place.Top - place.Bottom) <= 2.01
				&& found.Width >= 16 && found.Height >= place.Height - 1.01 && LayoutInformation.GetLayoutClip(shape) is null;
		}
	}

	/// <summary>
	/// The Options tab’s font and size: every part of the window takes them at once, the window grows with larger text, and Windows’
	/// own font gives everything the size that it had, or that the user gave it since.
	/// </summary>
	internal static void TheFont()
	{
		using var stage = new Stage(Folder, prepare: Users);
		var window = stage.Window;
		try
		{
			stage.ShowOptions();
			stage.Open("source", "buds", "monitor");
			var usual = Sizes();
			stage.Is("1", $"{window.FontBox.Items.Count}", "the fonts are not read before the Options tab is opened");
			stage.Tab("Options");
			Stage.PumpUntil(() => window.FontBox.Items.Count > 1, "the fonts");
			stage.Is($"{AppFonts.DefaultFont}, Default", $"{window.FontBox.SelectedItem}, {((string)window.SizeBox.SelectedItem).Split(' ')[0]}", "Windows’ own first");
			foreach (var (font, points) in new[] { ("Segoe UI", 6.75), ("Segoe UI", 9), ("Segoe UI", 13.5), ("Verdana", 9), ("Verdana", 13.5), ("Consolas", 10.5) })
			{
				Choose(font, points);
				stage.Is($"{font} {points * 96 / 72}, {font} {points}", $"{window.InfoPanel.HeadLabel.FontFamily} {window.InfoPanel.HeadLabel.FontSize}, {Saved()}",
					$"{font}, {points} pt: the window’s text and the settings");
				foreach (var tab in new[] { "Devices", "Options", "Log", "Help" })
				{
					stage.Tab(tab);
					stage.Is("", stage.CutTexts(), $"the texts cut short on the {tab} tab");
				}
				stage.Holds(points <= 9 && font == "Segoe UI" ? Sizes() == usual : window.Width > 1280 && window.DevicesGrid.Columns[0].ActualWidth > 100,
					$"the window and its columns have the room for it: {Sizes()}");
				var screen = SystemParameters.WorkArea;
				stage.Holds(window.Left >= screen.Left && window.Top >= screen.Top && window.Left + window.Width <= screen.Right
					&& window.Top + window.Height <= screen.Bottom, "all of it is on the screen");
			}
			Choose(null, null);
			stage.Is($"{usual}, none none", $"{Sizes()}, {Saved()}", "Windows’ own again");

			Stage.Note("- a window the user made wider, then maximized");
			window.Width = 1300;
			Choose("Segoe UI", 10.5);
			stage.Holds(Math.Abs(window.Width / 1300 - 10.5 / 9) < 0.02, $"larger text widens it as much: {window.Width}");
			window.WindowState = WindowState.Maximized;
			Choose(null, null);
			stage.Holds(window.ActualWidth >= SystemParameters.WorkArea.Width, "it stays maximized");
			window.WindowState = WindowState.Normal;
			Stage.Wait(0.3);
			stage.Is("1300, 780", $"{window.ActualWidth}, {window.ActualHeight}", "and goes back to the size that the user gave it");
		}
		finally
		{
			AppFonts.Show(new AppSettings(), Application.Current.Resources);
		}

		void Choose(string? font, double? points)
		{
			window.FontBox.SelectedItem = font ?? AppFonts.DefaultFont;
			window.SizeBox.SelectedIndex = ((List<double?>)stage.Get("_fontSizes")!).IndexOf(points);
			Stage.Wait(0.3);
		}

		string Sizes() => $"{window.ActualWidth} x {window.ActualHeight}, at least {window.MinWidth} x {window.MinHeight}: "
			+ string.Join(" ", window.DevicesGrid.Columns.Where(c => !c.Width.IsStar).Select(c => c.ActualWidth));

		static string Saved()
		{
			var saved = AppSettings.Load(AppSettings.DefaultPath);
			return $"{saved.InterfaceFont ?? "none"} {saved.InterfaceFontSize?.ToString() ?? "none"}";
		}
	}

	/// <summary>
	/// All text is as sharp as in Windows’ own programs: its letters stand on whole pixels and have ClearType, in the lists, menus and
	/// tooltips too, which open in see-through windows of their own.
	/// </summary>
	internal static void SharpText()
	{
		using var stage = new Stage(Folder, prepare: Users);
		var window = stage.Window;
		stage.ShowOptions();
		stage.Open("source", "buds", "monitor");
		try
		{
			foreach (var tab in new[] { "Devices", "Options", "Log", "Help" })
			{
				stage.Tab(tab);
				stage.Is("", string.Join(", ", Texts(window).Where(t => t.FontFamily.Source != "Segoe MDL2 Assets"
					&& TextOptions.GetTextFormattingMode(t) != TextFormattingMode.Display).Select(t => t.Text)), $"the texts on the {tab} tab that are not on whole pixels");
			}
			stage.Tab("Options");
			foreach (var isDark in new[] { false, true })
			{
				Stage.Note(isDark ? "- dark" : "- light");
				ThemeHelper.SwitchTheme(Application.Current.Resources, isDark ? ThemeType.Dark : ThemeType.Light);
				stage.Is(isDark ? "#FF5D5D5D" : "#FFBDBDBD", $"{window.LogDot.Fill}", "the grey of a tab’s dot, as in x360ce");
				window.SizeBox.IsDropDownOpen = true;
				Check("the list of a drop-down", window.SizeBox.Items.Count);
				window.SizeBox.IsDropDownOpen = false;
				var menu = new ContextMenu { PlacementTarget = window, Items = { new MenuItem { Header = "Copy" }, new MenuItem { Header = "Select All" } } };
				menu.IsOpen = true;
				Check("a menu", 2);
				menu.IsOpen = false;
				var tip = new ToolTip { PlacementTarget = window, Content = "Headphones", IsOpen = true };
				Check("a tooltip", 1);
				tip.IsOpen = false;
			}
		}
		finally
		{
			ThemeHelper.SwitchTheme(Application.Current.Resources, ThemeType.Light);
		}

		static IEnumerable<TextBlock> Texts(DependencyObject part) => Stage.Descendants(part).OfType<TextBlock>().Where(t => t.IsVisible && t.Text.Trim().Length > 0);

		void Check(string what, int count)
		{
			Stage.Wait(0.5);
			var popup = (FrameworkElement)PresentationSource.CurrentSources.Cast<PresentationSource>().Select(s => s.RootVisual)
				.Single(v => v?.GetType().Name == "PopupRoot" && Texts(v).Any());
			var texts = Texts(popup).ToList();
			stage.Is($"{count}, Display", $"{texts.Count}, {string.Join(" ", texts.Select(TextOptions.GetTextFormattingMode).Distinct())}", $"{what}: its texts");
			var picture = new RenderTargetBitmap((int)Math.Ceiling(popup.ActualWidth), (int)Math.Ceiling(popup.ActualHeight), 96, 96, PixelFormats.Pbgra32);
			picture.Render(popup);
			stage.Is("", string.Join(", ", texts.Where(t => !HasClearType(t)).Select(t => t.Text)), $"{what}: the texts without ClearType");
			Stage.Wait(0.2);

			// ClearType gives a letter’s edges colours, where grey text on a grey ground has none of its own.
			bool HasClearType(TextBlock text)
			{
				var place = text.TransformToAncestor(popup).TransformBounds(new Rect(text.RenderSize));
				var pixels = new byte[(int)place.Width * (int)place.Height * 4];
				picture.CopyPixels(new Int32Rect((int)place.X, (int)place.Y, (int)place.Width, (int)place.Height), pixels, (int)place.Width * 4, 0);
				return Enumerable.Range(0, pixels.Length / 4).Count(i => Math.Abs(pixels[i * 4] - pixels[i * 4 + 2]) > 24) > 8;
			}
		}
	}

	/// <summary>
	/// A face in a state’s colour, green, yellow or red, has no line of another colour round it: at rest, under the mouse and while the
	/// user types there, in either theme.
	/// </summary>
	internal static void StateColours()
	{
		using var stage = new Stage(Folder, prepare: Users);
		var window = stage.Window;
		stage.Open("source", "buds", "monitor");
		try
		{
			foreach (var isDark in new[] { false, true })
			{
				Stage.Note(isDark ? "- dark" : "- light");
				ThemeHelper.SwitchTheme(Application.Current.Resources, isDark ? ThemeType.Dark : ThemeType.Light);
				foreach (var (delay, colour) in new[] { ("-598", "yellow"), ("-377", "green"), ("-100", "red") })
				{
					stage.Type(delay);
					Stage.Wait(0.1);
					stage.Is(colour, stage.Colour(window.PlayerDelayBox), $"the box with {delay}");
					stage.Is("", Lines(), "faces with a line of another colour, while typing");
					stage.GoTo(window.ConfigureButton);
					stage.Is("", Lines(), "at rest");
					stage.MouseTo(window.PlayerDelayBox);
					stage.Holds(window.PlayerDelayBox.IsMouseOver, "the mouse is on the box");
					stage.Is("", Lines(), "under the mouse");
					stage.MouseTo(window.InfoPanel);
				}
			}
		}
		finally
		{
			ThemeHelper.SwitchTheme(Application.Current.Resources, ThemeType.Light);
		}

		// The controls whose face has a state’s colour, and an edge pixel of another, with that one.
		string Lines()
		{
			var picture = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
			picture.Render(window);
			var states = new[] { "ColorActive", "ColorOver", "ColorRecord" }.Select(k => ((SolidColorBrush)window.FindResource(k)).Color).ToList();
			var (coloured, found) = (0, new List<string>());
			foreach (var part in Stage.Descendants(window).OfType<Control>().Where(c => c is TextBox or ComboBox or ProgressBar && c.IsVisible && c.ActualHeight >= 8))
			{
				var place = part.TransformToAncestor(window).TransformBounds(new Rect(part.RenderSize));
				var (left, right, top, bottom) = ((int)place.Left, (int)place.Right - 1, (int)place.Top, (int)place.Bottom - 1);
				var middle = (top + bottom) / 2;
				// Left of a number, and of a drop-down’s text.
				var face = Pixel(left + 3, middle);
				if (!states.Contains(face))
					continue;
				coloured++;
				found.AddRange(new[] { Pixel(left, middle), Pixel(right, middle), Pixel(left + 8, top), Pixel(left + 8, bottom) }
					.Where(c => c != face).Distinct().Select(c => $"{(part.Name.Length > 0 ? part.Name : part.GetType().Name)} {c} round {face}"));
			}
			stage.Holds(coloured >= 6, $"{coloured} coloured faces: the status and Sync in the list, the audio delay and the players’");
			return string.Join(", ", found);

			Color Pixel(int x, int y)
			{
				var pixel = new byte[4];
				picture.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
				return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
			}
		}
	}

	/// <summary>The sound itself: what the headphones play, frame by frame, and what reaches each phone, while the others come and go.</summary>
	internal static void Sound()
	{
		var (first, second) = (new Device(), new Device());
		using var stage = new Stage(Folder, prepare: s =>
		{
			Users(s);
			Target(s, first.ListenerId, 448, least: 150);
			Target(s, second.ListenerId, 300);
			Target(s, "slow", 700);
		});
		stage.Open("source", "buds", "monitor");
		var audio = stage.Audio;
		audio.Source.PlaysMusic = true;
		stage.Engine.Start();
		using var stays = stage.Join(second);
		var leaves = stage.Join(first);
		// The sound goes on by its own thread, as on Windows, however busy the window is. Were it to stand still for 100 ms, everyone
		// would start afresh, as they should after a pause.
		var stop = false;
		var (longest, busiest) = (0.0, 0.0);
		var stalls = new List<string>();
		var collections = new int[3];
		var doing = "start";
		Exception? fault = null;
		var sound = new Thread(() =>
		{
			var clock = System.Diagnostics.Stopwatch.StartNew();
			try
			{
				for (; !Volatile.Read(ref stop); Thread.Sleep(5))
				{
					var still = clock.Elapsed.TotalMilliseconds;
					longest = Math.Max(longest, still);
					var now = new[] { GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2) };
					if (still >= 30)
						stalls.Add($"{DateTime.Now:HH:mm:ss.fff}: {still:0} ms, collections {string.Join("/", now.Zip(collections, (a, b) => a - b))}, "
							+ $"{GC.GetTotalMemory(false) / 1048576} MB, {doing}");
					audio.Pass();
					collections = now;
					clock.Restart();
				}
			}
			catch (Exception ex) { fault = ex; }
		}) { Priority = ThreadPriority.AboveNormal };
		sound.Start();
		Play(1.5);
		longest = 0;
		var start = Now();
		var from = stays.Count;
		var events = new List<(string What, int At, int Packet)>();
		var rows = new List<(string What, string Rows, string Boxes)>();
		// Phones and a slow device come and go: nobody else may notice.
		After("a phone left", () => stage.Leave(leaves));
		After("it came back", () => leaves = stage.Join(first));
		After("it was forgotten", () =>
		{
			stage.Call("ForgetButton_Click", new Button { DataContext = stage.Row(first.ListenerId) }, new RoutedEventArgs());
			Stage.PumpUntil(() => stage.Items.Count(i => i.IsListener) == 1, "the forgotten phone to go");
		});
		After("a slow device joined", () => stage.Change("source", "buds", "slow", "monitor"));
		After("the slow device was unplugged", () => audio["slow"].Unplugged = true);
		After("the slow device left", () => stage.Change("source", "buds", "monitor"));
		audio["slow"].Unplugged = false;
		var headphones = Now();
		After("the headphones left", () => stage.Change("source", "monitor"));
		After("the headphones came back", () => stage.Change("source", "buds", "monitor"));
		After("the slow device joined again", () => stage.Change("source", "buds", "slow", "monitor"));
		var phone = stays.Count;
		stage.Said();
		After("CONFIGURE was pressed", () => stage.Click(stage.Window.ConfigureButton));
		Volatile.Write(ref stop, true);
		sound.Join();
		Stage.Note($"       {fault?.ToString() ?? "no fault on the way"}");
		var end = Now();
		Thread.Sleep(200);
		foreach (var (what, shown, boxes) in rows)
			Stage.Note($"       {what}: {shown}; {boxes}");
		stalls.ForEach(s => Stage.Note($"       still {s}"));
		Stage.Note($"       the longest the sound stood still: {longest:0} ms, and the window was busy: {busiest:0} ms");
		stage.Holds(longest < 100, "never long enough to start afresh");
		stage.Is("source 0/empty none, buds 221/0 green, phone 298/0 green", rows[0].Rows, "a phone left: the others are as before");
		stage.Is("-598 yellow, -598 yellow, -598 yellow, empty none", rows[0].Boxes, "and nothing is red");
		stage.Is("source 0/empty none, buds 221/0 green, slow 0/+127 red, phone 298/0 green", rows[3].Rows, "a slow device joins, late and red: the others are as before");
		Delay("buds", 221, start, headphones, "the headphones, through all until they left themselves");
		stage.Is("Video players need -725 ms. VLC: -725 ms. MPC-HC: -725 ms.", stage.Said(), "CONFIGURE");
		stage.Is("source 0/empty none, buds 348/0 green, slow 0/0 green, phone 425/0 green", stage.Rows(), "all in sync");
		Delay("buds", 348, end - 50 * SimulatedAudio.Period, end, "the headphones after CONFIGURE");
		Delay("slow", 0, end - 50 * SimulatedAudio.Period, end, "the slow device after CONFIGURE");
		stage.Is("2, 2", $"{audio["buds"].Opened}, {audio["slow"].Opened}", "each copy was opened once each time it joined");
		List<(uint Place, bool Start, short First)> packets;
		lock (stays.Packets)
			packets = stays.Packets.ToList();
		// Those before the first change are left out, as the sound may have stood still then: a busy PC can be late to start its thread.
		var compared = Enumerable.Range(from, packets.Count - from).ToList();
		// Where a phone starts afresh, what was still queued for it is dropped: that is no loss.
		var lost = compared.Where(i => !packets[i].Start && packets[i].Place != packets[i - 1].Place + SimulatedAudio.Period).ToList();
		var restarts = compared.Where(i => packets[i].Start).ToList();
		stage.Is("", string.Join(", ", lost.Select(Where)), $"the phone that stayed: lost packets of {compared.Count}");
		// A new delay starts a phone afresh: nothing else does.
		stage.Is("CONFIGURE was pressed", string.Join(", ", restarts.Select(i => events.LastOrDefault(e => e.Packet <= i).What)), "the phone that stayed: starts afresh");
		// It may be a packet or two behind the headphones.
		stage.Holds(compared.Count >= (end - start) / SimulatedAudio.Period - 3, "it got every one");
		stage.Is("(True, 298), (True, 425)", string.Join(", ", stays.Configs.Where(c => c.Enabled)), "its delay changed with CONFIGURE alone");
		stage.Holds(ReferenceEquals(stage.Get("_engine"), stage.Engine), "the copying was never started afresh");
		stage.Is("1", audio.Source.Opened.ToString(), "the recording was opened once");
		leaves.Dispose();

		string Where(int packet) => $"packet {packet}, {events.LastOrDefault(e => e.Packet <= packet).What ?? "at first"}";

		int Now() => audio.Source.Played.Count;

		// So much of the sound, not of the clock: its thread sleeps for 5 ms or for 16, as Windows’ timer goes.
		void Play(double seconds)
		{
			for (var until = Now() + seconds * SimulatedAudio.SampleRate; Now() < until && sound.IsAlive; Thread.Sleep(20))
			{
				Stage.Pump();
				stage.ShowStatus();
			}
		}

		// Does something, and lets the sound go on for a second.
		void After(string what, Action change)
		{
			events.Add((what, Now(), stays.Count));
			doing = what;
			var clock = System.Diagnostics.Stopwatch.StartNew();
			change();
			busiest = Math.Max(busiest, clock.Elapsed.TotalMilliseconds);
			Play(1);
			rows.Add((what, stage.Rows(), stage.Boxes()));
		}

		void Delay(string id, int delay, int since, int to, string what)
		{
			string found;
			try { found = $"{audio.MusicDelay(id, since, to) / (double)PerMillisecond:0.##} ms"; }
			catch (AssertFailedException ex) { found = ex.Message; }
			stage.Is($"{24 + delay} ms", found, $"{what}: every frame of {(to - since) / PerMillisecond} ms, after the source");
		}
	}
}
