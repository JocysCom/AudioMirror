using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace JocysCom.AudioMirror;

/// <summary>
/// The window’s part for the video players: the audio delay that they need, as the largest lag or the user gives it, and a button for
/// each player that sets it there.
/// </summary>
public partial class MainWindow
{
	/// <summary>The video players, in the order of their buttons.</summary>
	private readonly VideoPlayer[] _players;

	private VideoPlayer[] GetPlayers() => new VideoPlayer[]
	{
		new("VLC", VlcButton, VlcDelayBox, PlayerIcons.FindVlc,
			() => PlayerSettings.IsVlcFound, () => PlayerSettings.IsVlcOpen, PlayerSettings.GetVlc, PlayerSettings.SetVlc),
		new("MPC-HC", MpcButton, MpcDelayBox, PlayerIcons.FindMpc,
			() => PlayerSettings.IsMpcFound, () => PlayerSettings.IsMpcOpen, PlayerSettings.GetMpc, PlayerSettings.SetMpc),
		new("mpv", MpvButton, MpvDelayBox, PlayerIcons.FindMpv,
			() => PlayerSettings.IsMpvFound, () => PlayerSettings.IsMpvOpen, PlayerSettings.GetMpv, PlayerSettings.SetMpv),
	};

	/// <summary>The number in the audio delay’s box; null while there is none.</summary>
	private int? NumberInBox
		// The minus sign of the Help tab too.
		=> int.TryParse(PlayerDelayBox.Text.Trim().Replace('\u2212', '-'), out var number) ? number : null;

	/// <summary>The audio delay for that number: the same, or the longest there is, as Audio Mirror can hold the sound back no longer.</summary>
	private int? DelayInBox => NumberInBox is { } number
		? Math.Max(-LagAlignment.MostDelayMilliseconds, Math.Min(LagAlignment.MostDelayMilliseconds, number)) : null;

	/// <summary>The audio delay being typed; null while the box has no number, or the delay in use.</summary>
	private int? TypedDelay => DelayInBox == _settings.PlayerDelay ? null : DelayInBox;

	/// <summary>The audio delay in use, as its box shows it.</summary>
	private string PlayerDelayText => _settings.PlayerDelay?.ToString() ?? "";

	/// <summary>Puts the audio delay in use in its box, in place of what was typed.</summary>
	private void ShowPlayerDelay()
	{
		var text = PlayerDelayText;
		if (PlayerDelayBox.Text == text)
			return;
		PlayerDelayBox.Text = text;
		// The user may go on typing.
		PlayerDelayBox.CaretIndex = text.Length;
	}

	/// <summary>Lines everything up with this audio delay from now on.</summary>
	/// <param name="isFixed">It is the user’s own, and stays.</param>
	private void UsePlayerDelay(int? delay, bool isFixed)
	{
		(_settings.PlayerDelay, _settings.PlayerDelayFixed) = (delay, isFixed);
		ShowPlayerDelay();
		ApplyChanges();
	}

	/// <summary>
	/// Shows at each key how good the number typed is: the list, the colours and the drop-down, as it will be a fixed delay. The sound,
	/// the players and the settings wait until the user has stopped typing: nobody wants to hear -1500 as -1, -15 and -150 first.
	/// </summary>
	private void PlayerDelayBox_TextChanged(object sender, TextChangedEventArgs e)
	{
		if (_loading)
			return;
		AlignDevices();
		if (TypedDelay is not null || NumberInBox != DelayInBox)
		{
			_typingTimer.Stop();
			_typingTimer.Start();
			return;
		}
		// A device that came or changed meanwhile was lined up with the typed number, which is gone now, and may have to be configured.
		UpdateCopying();
		if (_heldBack)
			QueueAutoConfigure();
	}

	/// <summary>Uses the audio delay typed in its box, if there is one, fixed from then on.</summary>
	private void UseTypedDelay()
	{
		var warning = NumberInBox == DelayInBox ? null
			: $"The longest delay is {DelayInBox}\u00a0ms: Audio Mirror can hold the sound back no longer.";
		if (TypedDelay is { } delay)
		{
			UsePlayerDelay(delay, isFixed: true);
			TakeUpDelay(warning);
		}
		else if (warning is not null)
		{
			// The longest delay was in use already.
			ShowPlayerDelay();
			Tell(MessageBoxImage.Warning, warning);
		}
	}

	/// <summary>
	/// Once the user has chosen another audio delay, or what it is based on: says what a fixed one leaves out of sync, as CONFIGURE
	/// keeps it, and starts Auto configure.
	/// </summary>
	/// <param name="warning">What to say before that.</param>
	private void TakeUpDelay(string? warning = null)
	{
		var notes = FixedDelay is null ? new() : OutOfSyncNotes();
		if (warning is not null)
			notes.Insert(0, (MessageBoxImage.Warning, warning));
		if (notes.Count > 0)
			Tell(notes);
		QueueAutoConfigure();
	}

	/// <summary>Enter uses what is typed at once; Escape puts the delay in use back.</summary>
	private void PlayerDelayBox_KeyDown(object sender, KeyEventArgs e)
	{
		if (e.Key != Key.Enter && e.Key != Key.Escape)
			return;
		e.Handled = true;
		if (e.Key == Key.Escape)
			ShowPlayerDelay();
		else if (NumberInBox is null)
			Tell(MessageBoxImage.Warning, "Type the delay in milliseconds, such as -180, or choose ‘based on the largest lag’.");
		else
			UseTyped();
	}

	/// <summary>
	/// Keeps what the audio delay is based on, and uses the one that goes with the largest lag as soon as the user chooses that. The
	/// second choice, a fixed one, keeps the delay there is.
	/// </summary>
	private void DelayBasisBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
	{
		var isFixed = DelayBasisBox.SelectedIndex == 1;
		// The window shows what is kept or typed, too.
		if (isFixed == IsFixed)
			return;
		UsePlayerDelay(isFixed ? _settings.PlayerDelay : ShortestDelay, isFixed);
		TakeUpDelay();
	}

	/// <summary>Sets the audio delay in use in the player whose button was pressed; 0 resets the player.</summary>
	private void PlayerButton_Click(object sender, RoutedEventArgs e)
	{
		// Alt and the button’s letter leave the focus, and what is typed, in its box.
		UseTyped();
		if (_settings.PlayerDelay is { } delay)
			Tell(new[] { _players.First(p => p.Button == sender).Set(delay) });
		else
			Tell(MessageBoxImage.Warning, "Type the delay in milliseconds, such as -180, or 0 to reset the player.");
		ReadPlayers();
	}

	/// <summary>The user may have changed a player’s delay in the player meanwhile.</summary>
	private void Window_Activated(object sender, EventArgs e) => ReadPlayers();

	/// <summary>Reads the audio delay in each player’s settings, and shows how the devices and listeners go with it.</summary>
	private void ReadPlayers()
	{
		foreach (var player in _players)
			player.Show();
		ShowSync();
	}

	/// <summary>Gives each player’s button, and the box after it, its hover help.</summary>
	private void AddPlayerHelp()
	{
		var help = InfoPanel.HelpProvider;
		help.Add("VLC", "Sets the delay in VLC’s settings: ‘Tools’ → ‘Preferences’ → ‘Show settings’: ‘All’ → ‘Audio’ → "
			+ "‘Audio desynchronization compensation’. Close VLC first: it reads its settings when it starts, and writes them back "
			+ "when it closes. Type 0 as the audio delay first to reset VLC.", VlcButton);
		help.Add("MPC-HC", "Sets the delay in MPC-HC’s settings: ‘Options’ → ‘Audio Switcher’ → ‘Audio time shift’, which "
			+ "works while the ‘Audio Switcher’ is on. Close MPC-HC first: it reads its settings when it starts, and writes them back "
			+ "when it closes. Type 0 as the audio delay first to reset MPC-HC.", MpcButton);
		// True also without mpv: SVP works inside the other players too.
		const string aboutSvp = " With SVP in MPC-HC, MPC-HC’s own delay applies. In VLC, SVP replaces the delay with its own: use "
			+ "MPC-HC or mpv instead.";
		help.Add("MPV (SVP)", "Sets the delay in the settings of mpv, the player that comes with SVP 4: audio-delay, in seconds, "
			+ "in %APPDATA%\\mpv\\mpv.conf. Close mpv first: it reads its settings when it starts. Type 0 as the audio delay first to "
			+ "reset mpv." + aboutSvp, MpvButton);
		foreach (var player in _players)
		{
			var (button, name) = (player.Button, player.Name);
			help.Add($"Audio delay in {name}", $"The audio delay in {name}’s settings, in milliseconds. Green: every playing "
				+ "device is in sync with the picture. Yellow: in sync too, but the delay is longer than needed, which leaves room for "
				+ "slower devices. Red: a playing device is out of sync, or not measured. Empty: "
				+ $"{name} was not found. A change made in {name} shows here once you are back in Audio Mirror.", player.Box);
			// A button that is off does not notice the mouse: the panel that holds it does, and only then is the mouse on the panel
			// itself.
			var panel = (Panel)button.Parent;
			panel.IsMouseDirectlyOverChanged += (s, e) =>
			{
				if (panel.IsMouseDirectlyOver)
					InfoPanel.ShowHelp(help.GetHelpHead(button), $"{name}’s settings were not found, so its button is off. If {name} "
						+ $"is installed, start it once and close it.{(button == MpvButton ? aboutSvp : "")}");
			};
			panel.MouseLeave += (s, e) => InfoPanel.HideHelp();
		}
	}
}
