using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Xml.Linq;
using JocysCom.AudioMirror.Audio;
using JocysCom.ClassLibrary.Controls.Themes;

namespace JocysCom.AudioMirror.Tests;

[TestClass]
public class AppSettingsTests
{
	/// <summary>A settings file in a folder of its own under the temporary folder, never the user’s real settings.</summary>
	private string _path = "";

	[TestInitialize]
	public void Initialize()
		=> _path = Path.Combine(Path.GetTempPath(), "AudioMirrorTests_" + Guid.NewGuid().ToString("N"), "Settings.xml");

	[TestCleanup]
	public void Cleanup()
	{
		var folder = Path.GetDirectoryName(_path)!;
		if (Directory.Exists(folder))
			Directory.Delete(folder, true);
	}

	[TestMethod]
	public void SavesAndLoadsTheSettings()
	{
		var settings = new AppSettings { StartWithWindows = true };
		var target = settings.GetDevice("target-id");
		target.Name = "Speakers (USB Transmitter)";
		target.Enabled = true;
		target.Silent = true;
		target.DelayMilliseconds = 15;
		target.LagMilliseconds = 245;
		target.LeastDelayMilliseconds = 150;
		settings.GetDevice("not measured");
		settings.PlayerDelay = -598;
		settings.PlayerDelayFixed = true;
		settings.AutoConfigure = true;
		settings.Theme = ThemeType.Dark;
		settings.InterfaceFont = "Verdana";
		settings.InterfaceFontSize = 10.5;
		settings.ChirpCount = 12;
		settings.KeepLog = true;
		settings.SaveLog = true;
		settings.LogFolder = @"D:\Logs";
		settings.CrashShown = "AudioMirror_2026-12-17_15-42-10_Crash.txt";
		settings.MicrophoneSwitchedOn = "microphone-id";
		settings.MicrophoneEffects.Add(new() { DeviceId = "microphone-id", On = true });
		settings.RestoreCommunication = false;
		var device = settings.GetDefault(DefaultKind.PlaybackCommunication);
		device.WindowsIds = new() { "headset-id", "speakers-id" };
		device.MirrorId = "cable-id";
		device.Changed = true;
		settings.Listeners = new ListenerSettings
		{
			Enabled = true, Address = "192.168.1.20", Port = 8766, Https = true, AccessKey = "k", Identity = "i", Authority = "a",
			AllowedNetworks = { "{0A1B2C3D-4E5F-4061-8273-94A5B6C7D8E9}" }, Known = { new KnownListener { Id = "listener:1", PublicKey = "p" } },
		};
		settings.Save(_path);
		// Saving again replaces the file.
		settings.Save(_path);
		StringAssert.Matches(File.ReadAllText(_path), new(@"<Targets>\s*<TargetSetting>"),
			"The files of older versions have the devices under these names.");
		var loaded = AppSettings.Load(_path);
		Assert.IsTrue(loaded.StartWithWindows);
		Assert.AreEqual(2, loaded.Devices.Count);
		var loadedTarget = loaded.Devices[0];
		Assert.AreEqual("target-id", loadedTarget.DeviceId);
		Assert.AreEqual("Speakers (USB Transmitter)", loadedTarget.Name);
		Assert.IsTrue(loadedTarget.Enabled);
		Assert.IsTrue(loadedTarget.Silent, "A device nobody hears as the source stays silent the next time it is the source.");
		Assert.AreEqual(15, loadedTarget.DelayMilliseconds);
		Assert.AreEqual(245, loadedTarget.LagMilliseconds);
		Assert.AreEqual(150, loadedTarget.LeastDelayMilliseconds, "A listener’s network is as slow the next time it joins.");
		Assert.IsNull(loaded.Devices[1].LagMilliseconds, "A device whose lag was never measured has none.");
		Assert.AreEqual(-598, loaded.PlayerDelay, "The devices are lined up with the delay the players have, at the next start too.");
		Assert.IsTrue(loaded.PlayerDelayFixed, "The user’s own delay stays theirs.");
		Assert.IsTrue(loaded.AutoConfigure);
		Assert.AreEqual(ThemeType.Dark, loaded.Theme);
		Assert.AreEqual(("Verdana", 10.5), (loaded.InterfaceFont, loaded.InterfaceFontSize));
		Assert.AreEqual(12, loaded.ChirpCount);
		Assert.IsTrue(loaded.KeepLog && loaded.SaveLog);
		Assert.AreEqual(@"D:\Logs", loaded.LogFolder);
		Assert.AreEqual("AudioMirror_2026-12-17_15-42-10_Crash.txt", loaded.CrashShown, "A crash already shown is not shown again.");
		Assert.AreEqual("microphone-id", loaded.MicrophoneSwitchedOn, "A microphone left on must be known at the next start.");
		Assert.AreEqual("microphone-id True", $"{loaded.MicrophoneEffects.Single().DeviceId} {loaded.MicrophoneEffects.Single().On}",
			"What a microphone’s effects were must be known after a crash.");
		Assert.IsTrue(loaded.RestorePlayback && !loaded.RestoreCommunication && loaded.RestoreRecording);
		Assert.AreEqual(1, loaded.Defaults.Count);
		var loadedDevice = loaded.GetDefault(DefaultKind.PlaybackCommunication);
		Assert.AreEqual("headset-id speakers-id cable-id", $"{string.Join(" ", loadedDevice.WindowsIds)} {loadedDevice.MirrorId}");
		Assert.IsTrue(loadedDevice.Changed, "What Windows gets back must be known after a crash.");
		var listeners = loaded.Listeners;
		Assert.IsTrue(listeners.Enabled && listeners.Https);
		Assert.AreEqual("192.168.1.20:8766 k i a", $"{listeners.Address}:{listeners.Port} {listeners.AccessKey} {listeners.Identity} {listeners.Authority}");
		Assert.AreEqual("listener:1 p", $"{listeners.Known.Single().Id} {listeners.Known.Single().PublicKey}");
		CollectionAssert.AreEqual(new[] { "{0A1B2C3D-4E5F-4061-8273-94A5B6C7D8E9}" }, listeners.AllowedNetworks);
		Assert.IsFalse(File.Exists(_path + ".tmp"), "The temporary file should be gone.");
	}

	[TestMethod]
	public void GivesTheDefaultsWithoutAFile()
	{
		var settings = AppSettings.Load(_path);
		Assert.IsFalse(settings.StartWithWindows);
		Assert.AreEqual(0, settings.Devices.Count);
		Assert.IsNull(settings.MicrophoneSwitchedOn);
		Assert.IsTrue(settings.RestorePlayback && settings.RestoreCommunication && settings.RestoreRecording,
			"Windows gets its default devices back until the user chooses otherwise.");
		Assert.IsNull(settings.PlayerDelay, "Until a device is measured, there is nothing to line up.");
		Assert.IsFalse(settings.PlayerDelayFixed, "The delay goes with the largest lag until the user fixes one.");
		Assert.IsFalse(settings.AutoConfigure, "Nothing changes by itself until the user asks for it.");
		Assert.AreEqual(ThemeType.Auto, settings.Theme, "The theme follows Windows until the user chooses otherwise.");
		Assert.IsTrue(settings.InterfaceFont is null && settings.InterfaceFontSize is null, "And so do the font and its size.");
		Assert.AreEqual(5, settings.ChirpCount);
		Assert.IsFalse(settings.KeepLog, "Nothing is noted until the user asks for it.");
		Assert.IsFalse(settings.SaveLog, "Nor saved day by day.");
		Assert.IsFalse(settings.Listeners.Enabled, "Nothing listens on the network until the user says so.");
		Assert.IsNull(MeasureWindow.SwitchOffLeftOn(settings), "Without a microphone left on, nothing is switched off.");
	}

	/// <summary>
	/// The Options tab’s theme drop-down lists its choices in the order of ThemeType, whose values its index stands for: System
	/// is Auto, which follows Windows’ setting for apps, and light colours under a high-contrast theme.
	/// </summary>
	[TestMethod]
	public void TheThemeDropDownListsTheChoicesInOrder()
	{
		var markup = TestApp.WindowMarkup;
		var at = markup.IndexOf("x:Name=\"ThemeBox\"");
		var box = markup.Substring(at, markup.IndexOf("</ComboBox>", at) - at);
		var choices = Regex.Matches(box, "<ComboBoxItem Content=\"([^\"]*)\"").Cast<Match>()
			.Select(m => m.Groups[1].Value).ToArray();
		CollectionAssert.AreEqual(new[] { "System", "Dark", "Light" }, choices);
		CollectionAssert.AreEqual(new[] { "Auto", "Dark", "Light" }, Enum.GetNames(typeof(ThemeType)));
		Assert.IsTrue(AppTheme.IsDark(ThemeType.Auto, appsUseLightTheme: false, highContrast: false));
		Assert.IsFalse(AppTheme.IsDark(ThemeType.Auto, appsUseLightTheme: true, highContrast: false));
		Assert.IsFalse(AppTheme.IsDark(ThemeType.Auto, appsUseLightTheme: false, highContrast: true));
		Assert.IsTrue(AppTheme.IsDark(ThemeType.Dark, appsUseLightTheme: true, highContrast: false), "Dark whatever Windows uses.");
		Assert.IsFalse(AppTheme.IsDark(ThemeType.Light, appsUseLightTheme: false, highContrast: false), "Light whatever Windows uses.");
	}

	/// <summary>The Options tab names the folder that holds the settings: its path can be selected and copied, not changed.</summary>
	[TestMethod]
	public void TheOptionsTabShowsTheSettingsFolder() => TestApp.RunOnItsOwnThread(() =>
	{
		var markup = TestApp.WindowMarkup;
		var box = Regex.Match(markup, "<TextBox\\s+x:Name=\"SettingsFolderBox\"[^>]*/>").Value;
		// Its label is elsewhere in the window.
		box = Regex.Replace(box, "AutomationProperties.LabeledBy=\"[^\"]*\"", "").Replace("<TextBox",
			"<TextBox xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" "
			+ "xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" "
			+ "xmlns:local=\"clr-namespace:JocysCom.AudioMirror;assembly=JocysCom-AudioMirror\"");
		var shown = (TextBox)XamlReader.Parse(box);
		Assert.AreEqual(Path.GetDirectoryName(AppSettings.DefaultPath), shown.Text);
		Assert.IsTrue(shown.IsReadOnly);
	});

	/// <summary>The Options tab’s settings stand in named groups, each with what belongs together.</summary>
	[TestMethod]
	public void TheOptionsTabGroupsItsSettings()
	{
		XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
		var tab = XDocument.Parse(TestApp.WindowMarkup).Descendants()
			.Single(e => (string?)e.Attribute(x + "Name") == "OptionsTab");
		var groups = tab.Descendants().Where(e => e.Name.LocalName == "GroupBox").Select(g => $"{(string?)g.Attribute("Header")}: "
			+ string.Join(" ", g.Descendants().Select(e => (string?)e.Attribute(x + "Name")).Where(n => n is not null && !n.EndsWith("Label"))));
		CollectionAssert.AreEqual(new[]
		{
			"General: StartWithWindowsCheckBox AbsoluteVolumeCheckBox",
			"Appearance: ThemeBox FontBox SizeBox",
			"Default devices: RestorePlaybackCheckBox RestoreCommunicationCheckBox RestoreRecordingCheckBox",
			"Settings: SettingsFolderBox SettingsFolderButton",
		}, groups.ToArray());
	}

	[TestMethod]
	public void GivesTheDefaultsForADamagedFile()
	{
		Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
		const string damaged = "<AppSettings><StartWithWindows>true";
		File.WriteAllText(_path, damaged);
		var settings = AppSettings.Load(_path);
		Assert.IsFalse(settings.StartWithWindows);
		Assert.AreEqual(damaged, File.ReadAllText(_path + ".damaged"), "The file is kept, as the defaults are saved over it.");
	}

	/// <summary>With the defaults instead, Audio Mirror would soon save them over the user’s settings.</summary>
	[TestMethod]
	public void GivesNothingForAFileItCannotOpen()
	{
		new AppSettings { PlayerDelay = -457 }.Save(_path);
		using (File.Open(_path, FileMode.Open, FileAccess.Read, FileShare.None))
			Assert.ThrowsExactly<IOException>(() => AppSettings.Load(_path));
		Assert.AreEqual(-457, AppSettings.Load(_path).PlayerDelay);
	}

	/// <summary>
	/// A file from an older version keeps its devices and its delay. The settings that are gone are ignored: copying always runs
	/// while Audio Mirror does, and every device and listener is lined up.
	/// </summary>
	[TestMethod]
	public void ReadsAFileWithRemovedSettings()
	{
		Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
		File.WriteAllText(_path, "<?xml version=\"1.0\"?><AppSettings><StartOnOpen>true</StartOnOpen><Targets><TargetSetting>"
			+ "<DeviceId>target-id</DeviceId><Name>Speakers</Name><Enabled>true</Enabled><DelayMilliseconds>5</DelayMilliseconds>"
			+ "</TargetSetting></Targets><LineUp>Network</LineUp><PlayerDelay>-457</PlayerDelay></AppSettings>");
		var settings = AppSettings.Load(_path);
		Assert.AreEqual(-457, settings.PlayerDelay);
		Assert.AreEqual(1, settings.Devices.Count);
		Assert.IsTrue(settings.Devices[0].Enabled);
		Assert.IsFalse(settings.Devices[0].Silent, "A file from before Silent existed has a source someone hears.");
		Assert.AreEqual(5, settings.Devices[0].DelayMilliseconds);
	}

	[TestMethod]
	public void StoresNoFixedTrayChoices()
	{
		new AppSettings { StartWithWindows = true }.Save(_path);
		var text = File.ReadAllText(_path);
		Assert.IsFalse(text.Contains("MinimizeToTray") || text.Contains("MinimizeOnClose") || text.Contains("StartWithWindowsState"),
			"The fixed tray choices should not be stored.");
	}

	/// <summary>The tray manager adds or removes the Windows start-up entry on this event.</summary>
	[TestMethod]
	public void TellsWhenStartWithWindowsChanges()
	{
		var settings = new AppSettings();
		var changes = new List<string?>();
		settings.PropertyChanged += (s, e) => changes.Add(e.PropertyName);
		settings.StartWithWindows = true;
		settings.StartWithWindows = true;
		settings.StartWithWindows = false;
		CollectionAssert.AreEqual(new[] { nameof(AppSettings.StartWithWindows), nameof(AppSettings.StartWithWindows) }, changes);
	}

	[TestMethod]
	public void ANewSourceGivesTheOldSourceItsStatus()
	{
		var settings = new AppSettings();
		settings.GetDevice("old source").Enabled = false;
		settings.GetDevice("enabled device").Enabled = true;
		settings.ChangeSource("old source", "enabled device");
		Assert.IsTrue(settings.GetDevice("old source").Enabled, "The old source should play a copy, as the new source did.");
		settings.GetDevice("disabled device").Enabled = false;
		settings.ChangeSource("enabled device", "disabled device");
		Assert.IsFalse(settings.GetDevice("enabled device").Enabled, "The old source should be disabled, as the new source was.");
	}

	[TestMethod]
	public void KeepsOneSettingPerDevice()
	{
		var settings = new AppSettings();
		var first = settings.GetDevice("device");
		var second = settings.GetDevice("device");
		Assert.AreSame(first, second);
		Assert.AreEqual(1, settings.Devices.Count);
	}
}
