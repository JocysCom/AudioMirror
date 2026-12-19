using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace JocysCom.AudioMirror;

/// <summary>
/// The window’s part for hover help: what the info panel at the top says about the control, or the part of the list, that the mouse
/// is on.
/// </summary>
public partial class MainWindow
{
	/// <summary>The help of each of the list’s columns.</summary>
	private Dictionary<DataGridColumn, (string Head, string Body)> _columnHelp = new();

	/// <summary>The help of the columns that mean something else in a listener’s row.</summary>
	private Dictionary<DataGridColumn, (string Head, string Body)> _listenerHelp = new();

	/// <summary>The list’s cell the mouse is on; null while it is on none.</summary>
	private DataGridCell? _cellUnderMouse;

	/// <summary>Gives each control and each of the list’s columns its hover help.</summary>
	private void AddHelp()
	{
		InfoPanel.SetImage(LoadIconImage());
		var help = InfoPanel.HelpProvider;
		help.Add("Audio delay for video players", "Headphones play late, so players play a video’s sound earlier by this delay. It stays "
			+ "when devices come and go, until ‘CONFIGURE’ needs another. Type your own, such as -1500, to fix it: it is used a second "
			+ "after you stop typing. Green: all in sync. Yellow: longer than needed. Red: something is out of sync, or not measured.",
			PlayerDelayLabel, PlayerDelayBox);
		help.Add("What the delay is based on", "The largest lag: the shortest delay that suits every playing device. A "
			+ "slower device needs a longer one, and a player must be closed to change it. A fixed delay: your own, whatever the devices "
			+ "need. With a long one, such as -1500, slower devices can join while everyone keeps watching, but the sound of other "
			+ "programs, such as a browser, is late by as much.", DelayBasisBox);
		help.Add("Players", "Each button sets the audio delay for video players in that player’s settings, and the box after "
			+ "it shows the delay the player has now. Close the player first.", PlayersLabel);
		AddPlayerHelp();
		help.Add("Recommended source", "The source plays first, and nothing can delay it: a source faster "
			+ "than a copy is heard before the picture and the copy. So the slowest playing device makes the best source: every other "
			+ "can wait for it. Choose ‘Source’ in its row, or press ‘CONFIGURE’, which also sets the video players.",
			RecommendedSourceLabel);
		help.Add("CONFIGURE", "Clears the red marks. It finds the shortest audio delay for video players that suits every "
			+ "playing device, or keeps a fixed one, sets it in each player that needs it, and makes the recommended device the source, "
			+ "but keeps Source\u00a0(∅). Close the players first. A device without a lag is left out: measure it first.",
			ConfigureButton);
		help.Add("Auto configure", "Audio Mirror does what ‘CONFIGURE’ does by itself, when you save a lag, or when a "
			+ "device with a lag connects and is out of sync. One that connects in sync, or leaves, changes nothing. While a player that "
			+ "needs another delay is open, or any player when the source would change, it waits until you close the player, so that "
			+ "a video being watched stays in sync.", AutoConfigureCheckBox);
		help.Add("Devices", "System devices, then network devices: phones, tablets and computers that listen in a browser. "
			+ "The dot is green while only the source plays, yellow while an Enabled one plays the source’s sound too, and grey without a source.",
			DevicesHeader);
		_columnHelp = new()
		{
			[StatusColumn] = ("Status", "Source – the Windows default device for sound and calls. Audio Mirror sends the Source’s "
				+ "audio to Enabled devices. Its volume can limit the volume of other devices.\n"
				+ "Source\u00a0(∅) – a device no one hears: ‘CONFIGURE’ will not switch to another Source."),
			[DeviceColumn] = ("Device", "System devices, as they connect and disconnect, then network devices: phones, tablets and "
				+ "computers that listen in a browser, greyed while they are not connected. When a device cannot play, its status is "
				+ "red and an icon follows its name: point at either to see why."),
			[VolumeColumn] = ("Volume", "The device’s volume, the same as in Windows’ settings. The speaker button, or the slider at 0, "
				+ "mutes it. Turning the source down or muting it can do the same to every device and listener: some sources, such as "
				+ "displays, leave their volume to Windows, which changes the sound before Audio Mirror copies it."),
			[EffectsColumn] = ("Effects", "Windows’ audio enhancements for the device, ‘Device Default Effects’ in its sound settings: "
				+ "processing by its driver, which can change the sound. Untick to play the sound as it is."),
			[MicrophoneColumn] = ("Microphone", "The device’s own microphone, as on the ‘Recording’ tab of Windows’ Sound settings. Many headsets "
				+ "play lower-quality sound while their microphone is in use: untick to prevent it."),
			[BufferColumn] = ("Buffer", "Sound waiting to play on this device: the copy plays about this much later than the source. It settles near "
				+ "25\u00a0ms plus the device’s ‘Delay’."),
			[SpeedColumn] = ("Speed", "How much faster (+) or slower (-) than normal the copy plays, in parts per million, to keep pace with "
				+ "the source’s clock. Too small to hear."),
			[DropoutsColumn] = ("Dropouts", "Times this copy ran out of sound, each a short gap. If the number keeps growing, give it a few ms "
				+ "more delay: in its ‘Delay’ box or, once it has a lag, by a longer audio delay for video players."),
			[LagColumn] = ("Lag", "How long after Windows plays a sound the device is heard: mostly a Bluetooth headset’s own buffer, which "
				+ "Windows and players do not count. Measure it with the stopwatch while the device is Enabled, by microphone or by "
				+ "eye and ear, or type it: it is used a second after you stop typing. Playing devices with a lag are lined up with the "
				+ "audio delay for video players, below."),
			[DelayColumn] = ("Delay", "Extra delay for this copy, to line it up with the audio delay for video players, and so with the "
				+ "other devices. Audio Mirror sets it while the device has a lag; clear the lag to set it yourself. The source has none: "
				+ "it plays first."),
			[SyncColumn] = ("Sync", "How long after the picture in video players the device is heard, with the audio delay for video "
				+ "players below; minus is before the picture. Green while most people would not notice, from 45\u00a0ms before to "
				+ "125\u00a0ms after; red beyond, and without a number until it is measured. Empty and faded while the device is "
				+ "Disabled, Source\u00a0(∅) or not connected."),
			[ForgetColumn] = ("Forget", "For network devices, connected or not: forgets the device, and no other, and disconnects it. "
				+ "It needs the QR\u00a0code or the key to come back. If its owner knows the key, make a new key instead."),
		};
		const string systemDevicesOnly = "Only system devices have it.";
		_listenerHelp = new()
		{
			[StatusColumn] = ("Status", "Enabled listeners play the source’s sound; a Disabled one stays connected but plays nothing. To "
				+ "shut a device out, press ‘Forget’."),
			[DeviceColumn] = ("Network device", "A phone, tablet or computer that listens in its browser, with its address. Greyed while "
				+ "it is not connected: its settings wait for it, and ‘Forget’ shuts it out."),
			[VolumeColumn] = ("Volume", "Set the volume of a network device on the device itself."),
			[EffectsColumn] = ("Effects", systemDevicesOnly),
			[MicrophoneColumn] = ("Microphone", systemDevicesOnly),
			[BufferColumn] = ("Buffer", "Sound waiting to play on the listener, as its browser says: the margin that rides out network "
				+ "hiccups."),
			[SpeedColumn] = ("Speed", systemDevicesOnly),
			[DropoutsColumn] = ("Dropouts", "Times the listener ran out of sound, each a short gap. When it keeps happening, Audio Mirror "
				+ "adds to its delay. If the number still grows, bring the device nearer the Wi-Fi router, or use 5\u00a0GHz Wi-Fi: "
				+ "Bluetooth headphones share the 2.4\u00a0GHz radio."),
			[LagColumn] = ("Lag", "How long after this PC sends a sound the listener is heard: the network, the browser’s buffer and the "
				+ "headphones. Measure it with the stopwatch, holding the headphones to this PC’s microphone, or type it: it is used a "
				+ "second after you stop typing."),
			[DelayColumn] = ("Delay", "Extra delay for this listener, to line it up with the audio delay for video players, and so with the "
				+ "other devices, or to ride out its network’s hiccups. Audio Mirror sets it while the listener has a lag; clear the lag "
				+ "to set it yourself."),
		};
	}

	private void GridPart_MouseEnter(object sender, MouseEventArgs e)
	{
		_cellUnderMouse = sender as DataGridCell;
		if ((_cellUnderMouse?.Column ?? (sender as DataGridColumnHeader)?.Column) is { } column)
			ShowListHelp(column, _cellUnderMouse?.DataContext as DeviceItem);
	}

	private void GridPart_MouseLeave(object sender, MouseEventArgs e)
	{
		_cellUnderMouse = null;
		InfoPanel.HideHelp();
	}

	/// <summary>Shows what a column means or, on a red status and the name beside it, why the device does not play, with its row’s icon.</summary>
	private void ShowListHelp(DataGridColumn column, DeviceItem? item)
	{
		if (item is { HasProblem: true } && (column == StatusColumn || column == DeviceColumn))
			InfoPanel.ShowHelp(item.Name, item.Problem, item.ProblemImage);
		else if (item is { IsListener: true } && _listenerHelp.TryGetValue(column, out var help) || _columnHelp.TryGetValue(column, out help))
			// A microphone box shows which microphones it enables and disables.
			InfoPanel.ShowHelp(column == MicrophoneColumn && item is { HasMicrophone: true } ? item.MicrophoneNames : help.Head, help.Body);
	}

	/// <summary>The full name shows on a tooltip only while the list cuts it short.</summary>
	private void NameText_ToolTipOpening(object sender, ToolTipEventArgs e)
		=> e.Handled = sender is TextBlock block && !IsCutShort(block);

	/// <summary>Whether a text block shows its text cut short: the text, laid out whole, is wider than the block.</summary>
	internal static bool IsCutShort(TextBlock block)
	{
		var width = AppFonts.GetWidth(block.Text, new Typeface(block.FontFamily, block.FontStyle, block.FontWeight, block.FontStretch),
			block.FontSize, VisualTreeHelper.GetDpi(block).PixelsPerDip);
		// A pixel’s leeway: the block’s width is rounded to whole pixels, while the text’s is not.
		return width > block.ActualWidth + 1;
	}

	/// <summary>
	/// The program’s icon for the info panel: the icon’s frame drawn for the size on screen, or the next larger one shrunk
	/// smoothly, as WPF’s default scaling leaves jagged edges on a large frame shrunk to a small size. The size is set here
	/// because the theme sizes every image inside a content control to 16 pixels, for toolbar icons.
	/// </summary>
	private Image LoadIconImage()
	{
		const double size = 48;
		var pixels = size * VisualTreeHelper.GetDpi(this).DpiScaleX;
		var decoder = BitmapDecoder.Create(new Uri("pack://application:,,,/App.ico"), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
		var frame = decoder.Frames.Where(f => f.PixelWidth >= pixels).OrderBy(f => f.PixelWidth).FirstOrDefault()
			?? decoder.Frames.OrderByDescending(f => f.PixelWidth).First();
		var image = new Image { Source = frame, Width = size, Height = size };
		RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
		return image;
	}
}
