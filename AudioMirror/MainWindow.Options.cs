using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using JocysCom.AudioMirror.Audio;
using JocysCom.AudioMirror.Network;
using JocysCom.ClassLibrary.Controls.Themes;

namespace JocysCom.AudioMirror;

/// <summary>
/// The window’s part for the Options tab: starting with Windows, Windows’ Bluetooth absolute volume, the theme, the font and its size,
/// the default devices Windows gets back, and the settings folder.
/// </summary>
public partial class MainWindow
{
	/// <summary>The Size drop-down’s choices, in points: null for Windows’ own.</summary>
	private List<double?> _fontSizes = new();

	/// <summary>Shows the saved choices and Windows’ absolute volume setting, and gives their controls help.</summary>
	private void InitOptions()
	{
		StartWithWindowsCheckBox.IsChecked = _settings.StartWithWindows;
		// The drop-down lists the choices in the order of ThemeType.
		ThemeBox.SelectedIndex = (int)_settings.Theme;
		ShowFonts(new());
		FontBox.IsVisibleChanged += FontBox_IsVisibleChanged;
		var scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
		_fontSizes = AppFonts.GetSizes(_settings.InterfaceFontSize, scale);
		SizeBox.ItemsSource = _fontSizes.Select(size => AppFonts.GetSizeText(size, scale)).ToList();
		SizeBox.SelectedIndex = _fontSizes.IndexOf(_settings.InterfaceFontSize);
		AbsoluteVolumeCheckBox.IsChecked = AudioDevices.AbsoluteVolumeOff;
		RestorePlaybackCheckBox.IsChecked = _settings.RestorePlayback;
		RestoreCommunicationCheckBox.IsChecked = _settings.RestoreCommunication;
		RestoreRecordingCheckBox.IsChecked = _settings.RestoreRecording;
		var help = InfoPanel.HelpProvider;
		help.Add("Start app with Windows",
			"Opens Audio Mirror in the notification area when you sign in to Windows, so Enabled devices play the source’s sound "
			+ "from then on.", StartWithWindowsCheckBox);
		help.Add("Theme", "‘System’ follows Windows’ dark or light mode for apps, and changes with it. ‘Dark’ and ‘Light’ stay as "
			+ "chosen, whatever Windows uses.", ThemeLabel, ThemeBox);
		help.Add("Font", $"The font of Audio Mirror’s text. ‘{AppFonts.DefaultFont}’ is Windows’ own.", FontLabel, FontBox);
		help.Add("Size", "The size of Audio Mirror’s text, in points and in pixels on this screen. The window grows with it.",
			SizeLabel, SizeBox);
		help.Add("Turn off Bluetooth absolute volume on this PC",
			"For earbuds that go silent when the volume changes: some fail when a PC or phone sends them the change (Bluetooth "
			+ "absolute volume). Ticked, Windows changes the sound itself instead, so a Bluetooth source’s volume changes everyone’s. "
			+ "Needs Windows’ permission and a restart. On Android: ‘Developer options’ → ‘Disable absolute volume’.",
			AbsoluteVolumeCheckBox);
		help.Add("Restore default playback device on app close",
			"The device Windows played to when Audio Mirror started. Whenever Audio Mirror runs, the Source you chose replaces it. "
			+ "Untick to keep the Source as Windows’ default after closing. It also stays if the device is no longer connected.",
			RestorePlaybackCheckBox);
		help.Add("Restore default communication devices on app close",
			"The devices Windows used for calls when Audio Mirror started: the one that plays, which the Source replaces too, and "
			+ "the microphone. Untick to keep the ones in use when Audio Mirror closes.", RestoreCommunicationCheckBox);
		help.Add("Restore default recording device on app close",
			"The device Windows recorded from when Audio Mirror started. Switching a microphone on or off on the ‘Devices’ tab, or a change "
			+ "in Windows’ settings, can replace it. Untick to keep the one in use when Audio Mirror closes.", RestoreRecordingCheckBox);
		help.Add("Settings folder", "Audio Mirror keeps its settings here, in Settings.xml. The network keys in it are "
			+ "encrypted: they open only in your Windows account.", SettingsFolderLabel, SettingsFolderBox, SettingsFolderButton);
	}

	/// <summary>Names beside each check box the devices that are the default once Audio Mirror has closed with it ticked.</summary>
	private void ShowDefaults()
	{
		Show(RestorePlaybackCheckBox, DefaultKind.Playback);
		Show(RestoreCommunicationCheckBox, DefaultKind.PlaybackCommunication, DefaultKind.RecordingCommunication);
		Show(RestoreRecordingCheckBox, DefaultKind.Recording);

		void Show(CheckBox box, params DefaultKind[] kinds)
		{
			// The markup’s text, kept for when the devices change.
			box.Tag ??= box.Content;
			var names = kinds.Select(GetDefaultName).OfType<string>().ToList();
			var text = $"{box.Tag} ({(names.Count > 0 ? string.Join(", ", names) : "none")})";
			if (!text.Equals(box.Content))
				box.Content = text;
		}
	}

	/// <summary>The default’s name once Audio Mirror has closed, for a check box, or null when there is none.</summary>
	private string? GetDefaultName(DefaultKind kind)
	{
		try
		{
			// A single underscore would make the letter after it the one for Alt.
			return _defaults.GetIdAfterClosing(kind) is { } id ? AudioDevices.GetName(id).Replace("_", "__") : null;
		}
		catch (Exception ex) when (AudioDevices.IsDeviceError(ex))
		{
			// Unplugged in this moment.
			return null;
		}
	}

	private void SettingsFolderButton_Click(object sender, RoutedEventArgs e) => OpenFolder(AppSettings.DefaultFolder);

	/// <summary>Opens a folder in File Explorer, made first if nothing was saved in it yet.</summary>
	private void OpenFolder(string folder)
	{
		try
		{
			Process.Start(Directory.CreateDirectory(folder).FullName)?.Dispose();
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
		{
			// As one the user chose for the log on a drive that is no longer there.
			Tell(MessageBoxImage.Warning, $"The folder did not open: {ex.Message}");
		}
	}

	/// <summary>Saves which default devices Windows gets back.</summary>
	private void RestoreCheckBox_Changed(object sender, RoutedEventArgs e)
	{
		if (_loading)
			return;
		_settings.RestorePlayback = RestorePlaybackCheckBox.IsChecked == true;
		_settings.RestoreCommunication = RestoreCommunicationCheckBox.IsChecked == true;
		_settings.RestoreRecording = RestoreRecordingCheckBox.IsChecked == true;
		SaveSettings();
	}

	/// <summary>Turns Bluetooth absolute volume off or on with Windows’ permission, then shows what Windows has.</summary>
	private async void AbsoluteVolumeCheckBox_Changed(object sender, RoutedEventArgs e)
	{
		if (_loading)
			return;
		var off = AbsoluteVolumeCheckBox.IsChecked == true;
		AbsoluteVolumeCheckBox.IsEnabled = false;
		var result = await AdminTasks.StartAsync("absolute-volume", off ? "Off" : "On");
		AbsoluteVolumeCheckBox.IsEnabled = true;
		_loading = true;
		AbsoluteVolumeCheckBox.IsChecked = AudioDevices.AbsoluteVolumeOff;
		_loading = false;
		if (AdminTasks.Problem(result) is { } problem)
			Tell(MessageBoxImage.Warning, problem);
		else
			Tell(MessageBoxImage.Information, "Done: restart this PC for Windows to use it.");
	}

	/// <summary>Saves the choice; the tray manager adds or removes the Windows start-up entry when the setting changes.</summary>
	private void StartWithWindowsCheckBox_Changed(object sender, RoutedEventArgs e)
	{
		if (_loading)
			return;
		_settings.StartWithWindows = StartWithWindowsCheckBox.IsChecked == true;
		SaveSettings();
	}

	/// <summary>Shows the theme chosen at once, in every window, and keeps the choice.</summary>
	private void ThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
	{
		if (_loading)
			return;
		_settings.Theme = (ThemeType)ThemeBox.SelectedIndex;
		AppTheme.Choose(_settings.Theme);
		SaveSettings();
	}

	/// <summary>Lists the installed fonts once the Options tab is first shown: reading them takes a moment, so it is done in the background.</summary>
	private async void FontBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
	{
		FontBox.IsVisibleChanged -= FontBox_IsVisibleChanged;
		ShowFonts(await Task.Run(AppFonts.GetInstalled));
	}

	/// <summary>Lists fonts by name after Windows’ own, the one chosen among them.</summary>
	private void ShowFonts(List<string> fonts)
	{
		var loading = _loading;
		_loading = true;
		if (_settings.InterfaceFont is { } chosen && !fonts.Contains(chosen))
			fonts.Add(chosen);
		FontBox.ItemsSource = fonts.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).Prepend(AppFonts.DefaultFont).ToList();
		FontBox.SelectedItem = _settings.InterfaceFont ?? AppFonts.DefaultFont;
		_loading = loading;
	}

	/// <summary>Draws every window at once in the font and at the size chosen, and keeps the choice.</summary>
	private void FontBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
	{
		if (_loading)
			return;
		_settings.InterfaceFont = FontBox.SelectedIndex > 0 ? (string)FontBox.SelectedItem : null;
		_settings.InterfaceFontSize = _fontSizes[SizeBox.SelectedIndex];
		AppFonts.Show(_settings, Application.Current.Resources);
		FitText();
		SaveSettings();
	}
}
