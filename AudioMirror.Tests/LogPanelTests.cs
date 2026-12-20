using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace JocysCom.AudioMirror.Tests;

/// <summary>The Log tab: what it notes, what it leaves out, and what it tells of errors.</summary>
[TestClass]
public class LogPanelTests
{
	[TestMethod]
	public void NotesNothingUntilTheUserKeepsALog() => TestApp.Run(() =>
	{
		var panel = new LogPanel();
		panel.Add("before");
		panel.Add("an error before", MessageBoxImage.Error);
		AddChanges(panel, ("a", "Speakers", "Source"));
		Assert.AreEqual("", panel.LogBox.Text);
		Assert.IsNull(panel.NewError, "There is nothing to look at.");
		panel.Keep = true;
		panel.Add("while on");
		StringAssert.Matches(panel.LogBox.Text, new(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d  while on$"));
		panel.Keep = false;
		panel.Add("after");
		AssertNotes(panel, "while on");
	});

	[TestMethod]
	public void ItsTextCanBeSelectedAndCleared() => TestApp.Run(() =>
	{
		var panel = new LogPanel { Keep = true };
		panel.Add("one");
		panel.Add("two");
		AssertNotes(panel, "one", "two");
		Assert.IsTrue(panel.LogBox.IsReadOnly);
		panel.LogBox.SelectAll();
		Assert.AreEqual(panel.LogBox.Text, panel.LogBox.SelectedText);
		panel.ClearButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
		Assert.AreEqual("", panel.LogBox.Text);
		panel.Add("three");
		AssertNotes(panel, "three");
	});

	/// <summary>A log is copied and sent to others: nothing in it may help someone get in, or name the Windows account.</summary>
	[TestMethod]
	[DataRow("‘Android (Chrome) at 192.168.1.35’ joined to listen.", "‘Android (Chrome)’ joined to listen.")]
	[DataRow("Windows did not let Audio Mirror listen on 192.168.1.10: it is in use.", "Windows did not let Audio Mirror listen on (address): it is in use.")]
	[DataRow("192.168.1.10:8765 is in use.", "(address) is in use.")]
	[DataRow("Open http://192.168.1.10:8765/#c=abc to join.", "Open (link) to join.")]
	[DataRow("Open https://my-pc:8765/#k=abc.", "Open (link)")]
	[DataRow("Version 10.0.26300.1, 0.5 ms.", "Version 10.0.26300.1, 0.5 ms.")]
	[DataRow("'PresentationCore, Version=4.0.0.0, Culture=neutral' is missing.", "'PresentationCore, Version=4.0.0.0, Culture=neutral' is missing.")]
	[DataRow("Its delay is now at least 180\u00a0ms.", "Its delay is now at least 180 ms.")]
	public void LeavesOutAddressesAndLinks(string text, string noted) => Assert.AreEqual(noted, LogPanel.Clean(text));

	/// <summary>The program’s own version looks like an address, but the log starts with it.</summary>
	[TestMethod]
	public void KeepsTheProgramsVersion() => Assert.AreEqual(LogFiles.Heading, LogPanel.Clean(LogFiles.Heading));

	[TestMethod]
	public void LeavesOutTheAccountsFolder()
	{
		var folder = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
		Assert.AreEqual(@"Access to the path '%USERPROFILE%\AppData\Settings.xml' is denied.",
			LogPanel.Clean($@"Access to the path '{folder.ToUpperInvariant()}\AppData\Settings.xml' is denied."));
	}

	/// <summary>However long it is kept, the log takes little memory: the oldest lines go, each as a whole.</summary>
	[TestMethod]
	public void TheOldestLinesGoFirst() => TestApp.Run(() =>
	{
		var panel = new LogPanel { Keep = true };
		var line = new string('x', 1000);
		for (var i = 0; i < 2 * LogPanel.MostCharacters / line.Length; i++)
			panel.Add($"{i} {line}");
		Assert.IsTrue(panel.LogBox.Text.Length <= LogPanel.MostCharacters, $"{panel.LogBox.Text.Length} characters are kept.");
		Assert.IsTrue(panel.LogBox.Text.Length > LogPanel.MostCharacters / 2, $"Only {panel.LogBox.Text.Length} characters are kept.");
		StringAssert.Matches(panel.LogBox.Text, new(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d  \d+ x"));
		StringAssert.Contains(panel.LogBox.Text, $"  {2 * LogPanel.MostCharacters / line.Length - 1} x");
	});

	/// <summary>The window says what its lists show again and again: only what came, changed or went is noted, once.</summary>
	[TestMethod]
	public void NotesEachChangeOnce() => TestApp.Run(() =>
	{
		var panel = new LogPanel { Keep = true };
		AddChanges(panel, ("a", "Speakers", "Source"), ("b", "Headset", "Enabled, delay 0 ms"));
		AddChanges(panel, ("a", "Speakers", "Source"), ("b", "Headset", "Enabled, delay 0 ms"));
		AssertNotes(panel, "Speakers: Source", "Headset: Enabled, delay 0 ms");
		AddChanges(panel, ("a", "Speakers", "Source"), ("b", "Headset", "Enabled, delay 5 ms"));
		AssertNotes(panel, "Speakers: Source", "Headset: Enabled, delay 0 ms", "Headset: Enabled, delay 5 ms");
		AddChanges(panel, ("a", "Speakers", "Source"));
		AssertNotes(panel, "Speakers: Source", "Headset: Enabled, delay 0 ms", "Headset: Enabled, delay 5 ms", "Headset: disconnected");
		// A listener that leaves stays, away: it is noted once, and not again when it is forgotten.
		var phone = new DeviceItem("c", "Phone", DeviceStatus.Enabled, 0, isListener: true, isAway: true) { LagMilliseconds = 400 };
		AddChanges(panel, ("a", "Speakers", "Source"), ("c", "Phone", LogPanel.Describe(phone)));
		AddChanges(panel, ("a", "Speakers", "Source"));
		AssertNotes(panel, "Speakers: Source", "Headset: Enabled, delay 0 ms", "Headset: Enabled, delay 5 ms", "Headset: disconnected",
			"Phone: disconnected");
		// Switched on again later, the log starts with how things are then.
		panel.Keep = false;
		AddChanges(panel, ("a", "Speakers", "Source"));
		panel.ClearButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
		panel.Keep = true;
		AddChanges(panel, ("a", "Speakers", "Source"));
		AssertNotes(panel, "Speakers: Source");
		// So does another file of it, as on another day.
		panel.Start("Audio Mirror");
		AddChanges(panel, ("a", "Speakers", "Source"));
		AssertNotes(panel, "Speakers: Source", "Audio Mirror", "Speakers: Source");
	});

	/// <summary>A word stands for the icon the user is told it with, so that a search finds every error.</summary>
	[TestMethod]
	public void MarksErrorsAndWarnings() => TestApp.Run(() =>
	{
		var panel = new LogPanel { Keep = true };
		panel.Add("Settings not saved: the disk is full.", MessageBoxImage.Error);
		panel.Add("VLC is open: close it and try again.", MessageBoxImage.Warning);
		panel.Add("Phone joined to listen.", MessageBoxImage.Information);
		panel.AddChanges(new[]
		{
			("a", "Headset", "Enabled. The device is in use.", MessageBoxImage.Error), ("b", "Phone", "Enabled. Not playing.", MessageBoxImage.Warning),
			("c", "Speakers", "Source", MessageBoxImage.None),
		}, DateTime.UtcNow);
		AssertNotes(panel, "Error: Settings not saved: the disk is full.", "Warning: VLC is open: close it and try again.",
			"Phone joined to listen.", "Error: Headset: Enabled. The device is in use.", "Warning: Phone: Enabled. Not playing.", "Speakers: Source");
	});

	/// <summary>An error marks the tab until the user has looked there: the window colours the dot before the tab’s name by it.</summary>
	[TestMethod]
	public void AnErrorIsNewsUntilTheUserHasSeenTheTab() => TestApp.Run(() =>
	{
		var panel = new LogPanel { Keep = true };
		var changes = 0;
		panel.NewErrorChanged += (s, e) => changes++;
		var tabs = new TabControl { Items = { new TabItem { Content = new TextBlock() }, new TabItem { Content = panel } } };
		ShowOffScreen(tabs, () =>
		{
			panel.Add("as usual");
			panel.Add("close the player first", MessageBoxImage.Warning);
			Assert.IsNull(panel.NewError);
			Assert.AreEqual(0, changes);
			panel.Add("The disk is full at 192.168.1.35.", MessageBoxImage.Error);
			StringAssert.Matches(panel.NewError, new(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d  The disk is full\.$"), "As noted: without the address.");
			panel.Add("as usual");
			Assert.AreEqual(1, changes);
			tabs.SelectedIndex = 1;
			tabs.UpdateLayout();
			Assert.IsTrue(panel.IsVisible);
			Assert.IsNotNull(panel.NewError, "It stays marked while the user looks.");
			panel.Add("Another.", MessageBoxImage.Error);
			StringAssert.EndsWith(panel.NewError, "Another.");
			tabs.SelectedIndex = 0;
			tabs.UpdateLayout();
			Assert.IsNull(panel.NewError, "The user has seen it, and went to another tab.");
			Assert.AreEqual(3, changes);
			panel.Add("And another.", MessageBoxImage.Error);
			Assert.IsNotNull(panel.NewError);
			panel.ClearButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
			Assert.IsNull(panel.NewError, "Nothing is left to look at.");
		});
	});

	/// <summary>
	/// A device that is unplugged fails for a moment before it leaves the list, which is no error to look at. One that keeps failing
	/// is, once.
	/// </summary>
	[TestMethod]
	public void ADevicesErrorIsNewsOnceItLasts() => TestApp.Run(() =>
	{
		var panel = new LogPanel { Keep = true };
		var time = DateTime.UtcNow;
		var failing = new[] { ("a", "Headset", "Enabled. Windows cannot use it now.", MessageBoxImage.Error) };
		panel.AddChanges(failing, time);
		panel.AddChanges(Array.Empty<(string, string, string, MessageBoxImage)>(), time + LogPanel.LastingError);
		AssertNotes(panel, "Error: Headset: Enabled. Windows cannot use it now.", "Headset: disconnected");
		Assert.IsNull(panel.NewError, "It was unplugged.");
		time = time.AddMinutes(1);
		panel.AddChanges(failing, time);
		panel.AddChanges(failing, time + LogPanel.LastingError - TimeSpan.FromMilliseconds(1));
		Assert.IsNull(panel.NewError);
		panel.AddChanges(failing, time + LogPanel.LastingError);
		StringAssert.EndsWith(panel.NewError, "  Headset: Enabled. Windows cannot use it now.");
		panel.ClearButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
		panel.AddChanges(failing, time.AddHours(1));
		Assert.IsNull(panel.NewError, "The user has seen it.");
		panel.AddChanges(new[] { ("a", "Headset", "Enabled", MessageBoxImage.None) }, time.AddHours(2));
		panel.AddChanges(failing, time.AddHours(3));
		panel.AddChanges(failing, time.AddHours(4));
		Assert.IsNotNull(panel.NewError, "It fails again.");
		// One that only waits, for the user to press Listen on a phone, is none.
		panel.ClearButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
		var waiting = new[] { ("b", "Phone", "Enabled. Not playing.", MessageBoxImage.Warning) };
		panel.AddChanges(waiting, time);
		panel.AddChanges(waiting, time.AddHours(1));
		Assert.IsNull(panel.NewError);
	});

	/// <summary>The log up to a crash stands above what was noted since. Opened, the tab shows its latest lines, as a log does.</summary>
	[TestMethod]
	public void ShowsACrashAboveTheLog() => TestApp.Run(() =>
	{
		var panel = new LogPanel { Keep = true };
		panel.Add("after");
		panel.ShowCrash(string.Join("\r\n", Enumerable.Range(1, 200).Select(i => $"line {i}")) + "\r\n");
		StringAssert.StartsWith(panel.LogBox.Text, "line 1\r\nline 2\r\n");
		StringAssert.Matches(panel.LogBox.Text, new(@"line 200\r\n\r\n\d{4}-\d\d-\d\d \d\d:\d\d:\d\d  after$"));
		// As in the window, where another tab is open first: WPF then says that this one is loaded before it is drawn.
		var tabs = new TabControl { Items = { new TabItem { Content = new TextBlock() }, new TabItem { Content = panel } } };
		ShowOffScreen(tabs, () =>
		{
			GoTo(1);
			Assert.IsTrue(AtEnd(), "The latest lines are in view.");
			panel.Add("more");
			panel.UpdateLayout();
			Assert.IsTrue(AtEnd(), "They stay in view.");
			panel.LogBox.ScrollToHome();
			panel.UpdateLayout();
			panel.Add("even more");
			panel.UpdateLayout();
			Assert.AreEqual(0, panel.LogBox.VerticalOffset, "The user reads further up.");
			GoTo(0);
			for (var i = 0; i < 100; i++)
				panel.Add($"meanwhile {i}");
			GoTo(1);
			Assert.IsTrue(AtEnd(), "Opened again, it shows what came meanwhile.");
		});

		void GoTo(int tab)
		{
			tabs.SelectedIndex = tab;
			tabs.UpdateLayout();
		}

		bool AtEnd() => panel.LogBox.ExtentHeight > panel.LogBox.ViewportHeight
			&& panel.LogBox.VerticalOffset + panel.LogBox.ViewportHeight >= panel.LogBox.ExtentHeight - 1;
	});

	/// <summary>The check boxes and the folder show the settings and change them. What is not kept cannot be saved.</summary>
	[TestMethod]
	public void ChangesTheSettingsAsTheUserDoes() => TestApp.Run(() =>
	{
		var settings = new AppSettings { LogFolder = @"D:\Logs" };
		var folder = Path.Combine(Path.GetTempPath(), "AudioMirrorTests_" + Guid.NewGuid().ToString("N"));
		var panel = new LogPanel();
		panel.Show(settings, new LogFiles(settings, folder));
		ShowOffScreen(panel, () =>
		{
			var saves = 0;
			panel.SettingsChanged += (s, e) => saves++;
			Assert.AreEqual(@"D:\Logs", panel.FolderBox.Text);
			Assert.IsTrue(panel.FolderBox.IsReadOnly, "Browse changes it, to a folder that is there.");
			Assert.IsFalse(panel.Keep);
			Assert.IsFalse(panel.SaveCheckBox.IsEnabled);
			Click(panel.KeepCheckBox);
			Assert.IsTrue(settings.KeepLog && !settings.SaveLog);
			Assert.IsTrue(panel.SaveCheckBox.IsEnabled);
			Click(panel.SaveCheckBox);
			Assert.IsTrue(settings.KeepLog && settings.SaveLog);
			Assert.AreEqual(2, saves);
			Click(panel.KeepCheckBox);
			Assert.IsTrue(!settings.KeepLog && settings.SaveLog, "Kept again, the log is saved again.");
		});
		// And as the next start shows them.
		var next = new LogPanel();
		next.Show(new AppSettings { KeepLog = true, SaveLog = true }, new LogFiles(new AppSettings(), folder));
		Assert.IsTrue(next.Keep && next.SaveCheckBox.IsChecked == true);
		Assert.AreEqual(folder, next.FolderBox.Text);

		static void Click(CheckBox box)
		{
			box.IsChecked = box.IsChecked != true;
			box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
		}
	});

	/// <summary>Every line goes to the files too, as it is shown, and what the user cleared goes to none.</summary>
	[TestMethod]
	public void PassesTheLinesOnToTheFiles() => TestApp.Run(() =>
	{
		var folder = Path.Combine(Path.GetTempPath(), "AudioMirrorTests_" + Guid.NewGuid().ToString("N"));
		var settings = new AppSettings { KeepLog = true, SaveLog = true };
		var files = new LogFiles(settings, folder);
		var panel = new LogPanel();
		panel.Show(settings, files);
		panel.Add("cleared");
		panel.ClearButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
		panel.Add("Open http://192.168.1.10:8765/#c=abc to join.", MessageBoxImage.Warning);
		AddChanges(panel, ("a", "Speakers", "Source"));
		try
		{
			files.Finish();
			var saved = string.Concat(Directory.GetFiles(folder).OrderBy(f => f).Select(File.ReadAllText));
			Assert.AreEqual(panel.LogBox.Text + Environment.NewLine, saved);
			AssertNotes(panel, "Warning: Open (link) to join.", "Speakers: Source");
		}
		finally
		{
			Directory.Delete(folder, true);
		}
	});

	[TestMethod]
	public void DescribesADeviceAsItsRowDoes()
	{
		var item = new DeviceItem("a", "Headset", DeviceStatus.Enabled, 446) { LagMilliseconds = 137 };
		Assert.AreEqual("Enabled, lag 137 ms, delay 446 ms", LogPanel.Describe(item));
		item.Muted = true;
		Assert.AreEqual("Enabled, lag 137 ms, delay 446 ms, muted", LogPanel.Describe(item));
		item.ShowStatus(null, "The device is in use.");
		Assert.AreEqual("Enabled, lag 137 ms, delay 446 ms, muted. The device is in use.", LogPanel.Describe(item));
		item.Status = DeviceStatus.Disabled;
		item.ShowStatus(null, null);
		Assert.AreEqual("Disabled", LogPanel.Describe(item), "One that does not play has nothing more to say.");
		Assert.AreEqual("Enabled, delay 20 ms", LogPanel.Describe(new DeviceItem("b", "Phone", DeviceStatus.Enabled, 20, isListener: true)));
		Assert.AreEqual("Source (∅), lag 40 ms",
			LogPanel.Describe(new DeviceItem("c", "Cable", DeviceStatus.Silent, 0) { LagMilliseconds = 40 }), "The source has no delay.");
	}

	/// <summary>Shows the content in a window off the screen while the check runs.</summary>
	private static void ShowOffScreen(object content, Action check)
	{
		var window = new Window
		{
			Content = content, Width = 900, Height = 400, Left = -20000, Top = -20000,
			WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false,
		};
		window.Show();
		try
		{
			window.UpdateLayout();
			check();
		}
		finally
		{
			window.Close();
		}
	}

	/// <summary>What the window’s lists show now, with no problem in it.</summary>
	private static void AddChanges(LogPanel panel, params (string Id, string Name, string State)[] now)
		=> panel.AddChanges(now.Select(n => (n.Id, n.Name, n.State, MessageBoxImage.None)), DateTime.UtcNow);

	/// <summary>The log’s lines without their times.</summary>
	private static void AssertNotes(LogPanel panel, params string[] notes)
		=> CollectionAssert.AreEqual(notes, panel.LogBox.Text.Split(new[] { Environment.NewLine }, StringSplitOptions.None)
			.Select(line => line.Substring("2026-12-14 20:15:00  ".Length)).ToArray());
}
