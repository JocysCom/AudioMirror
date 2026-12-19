using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using JocysCom.AudioMirror.Audio;

namespace JocysCom.AudioMirror;

/// <summary>
/// The window’s part for lining the sound up: each device’s and listener’s lag, measured or typed, the delay that goes with it, and
/// how long after the picture each one is heard.
/// </summary>
public partial class MainWindow
{
	/// <summary>The lag window is open: every delay stays as it is meanwhile, as the lag is counted from when the device is due.</summary>
	private bool _measuring;

	#region Lag

	/// <summary>
	/// Measures a device’s or listener’s lag in a window of its own; a lag saved there lines the device up. The copying goes on
	/// meanwhile, so that the lag is the one the device has in use.
	/// </summary>
	private void MeasureButton_Click(object sender, RoutedEventArgs e)
	{
		if ((sender as FrameworkElement)?.DataContext is not DeviceItem item || GetSource() is not { } source)
			return;
		if (item.Status == DeviceStatus.Disabled)
		{
			Tell(MessageBoxImage.Information, $"Enable ‘{item.Name}’ first: its lag is measured while it plays.");
			return;
		}
		var device = _devices.FirstOrDefault(d => d.Id == item.DeviceId);
		var playsAfter = LagAlignment.PlaysAfter(item);
		_measuring = true;
		_deviceTimer.Stop();
		_networkTimer.Stop();
		// Nothing is copied while no device but the source plays: the source then plays the sounds itself.
		var window = new MeasureWindow(item, pulse => _engine?.PlayPulses(item.DeviceId, pulse, playsAfter)
			?? new PulsePlayer(() => AudioDevices.GetDevice(source.Id), pulse, playsAfter), () => GetMeasuringMicrophones(device),
			_defaults, _settings) { Owner = this };
		window.Measured += (s, outcome) => LogPanel.Add($"‘{item.Name}’, {outcome}");
		var save = window.ShowDialog() == true;
		_measuring = false;
		// The window was closed meanwhile, as with Exit on the tray icon: nothing starts again.
		if (_closed)
			return;
		if (save)
		{
			// The row as it is now: a listener that left or connected again meanwhile has a new one. One no longer listed, as once
			// listening is off, finds its lag in the settings when it comes back.
			if (FindRow(item.DeviceId) is { } row)
				row.LagMilliseconds = window.Lag;
			else
				_settings.GetDevice(item.DeviceId).LagMilliseconds = window.Lag;
		}
		_deviceTimer.Start();
		if (_settings.Listeners.Enabled)
			_networkTimer.Start();
		// Whatever the window held back: a listener may have joined or left meanwhile, or need a longer delay.
		ApplyChanges();
		QueueAutoConfigure(shorten: save);
	}

	/// <summary>The microphones connected now that can measure a device, or a listener when it is null: the best first.</summary>
	private static List<RecordingDevice> GetMeasuringMicrophones(PlaybackDevice? device)
	{
		var recordings = AudioDevices.GetRecordingDevices();
		// Not the device’s own microphone: a headset in use for a call plays lower-quality sound, with another lag.
		var own = device is null ? new List<string>() : AudioDevices.GetOwnMicrophones(device, recordings).Select(m => m.Id).ToList();
		return recordings.Where(r => r.IsMicrophone && !own.Contains(r.Id))
			.OrderByDescending(r => r.IsEnabled)
			.ThenByDescending(r => r.ContainerId == CoreAudio.ComputerContainerId)
			.ToList();
	}

	#endregion

	#region Line-up

	/// <summary>The audio delay for video players is the user’s own: being typed, or kept by their choice in the drop-down.</summary>
	private bool IsFixed => TypedDelay is not null || _settings.PlayerDelayFixed;

	/// <summary>The audio delay for video players that the window shows: the one being typed, or the one in use.</summary>
	private int? ShownDelay => TypedDelay ?? _settings.PlayerDelay;

	/// <summary>The user’s own audio delay for video players; null while it goes with the largest lag.</summary>
	private int? FixedDelay => IsFixed ? ShownDelay : null;

	/// <summary>The audio delay that goes with the largest lag: the shortest that suits everything that plays. Null while nothing has a lag.</summary>
	private int? ShortestDelay => LagAlignment.ShortestPlayerDelay(_items, _items.FirstOrDefault(i => i.IsSource));

	/// <summary>
	/// Gives each enabled copy and listener that has a measured lag the delay that goes with the audio delay for video players, also
	/// while that one is being typed, and shows how they go with the picture. The sound follows with <see cref="UpdateCopying"/>. The
	/// audio delay itself stays, once there is one.
	/// </summary>
	/// <returns>True when a delay changed, for the settings to be saved.</returns>
	private bool AlignDevices()
	{
		// Yellow while a device or listener plays the source’s sound, green while the source alone plays, grey without a source.
		DevicesDot.SetResourceReference(Shape.FillProperty, !_items.Any(i => i.IsSource) ? "ColorInactive"
			: _items.Any(i => i.Status == DeviceStatus.Enabled && !i.IsAway) ? "ColorOver" : "ColorActive");
		// A listener that has just joined plays with the delay it had.
		if (_measuring)
			return false;
		var changed = false;
		var loading = _loading;
		_loading = true;
		if (_settings.PlayerDelay is null && ShortestDelay is { } first)
		{
			_settings.PlayerDelay = first;
			// Not in place of what the user is typing.
			if (PlayerDelayBox.Text.Length == 0)
				ShowPlayerDelay();
			changed = true;
		}
		if (ShownDelay is { } playerDelay)
		{
			foreach (var (item, delay) in LagAlignment.Align(_items, playerDelay))
			{
				item.DelayMilliseconds = delay;
				var setting = _settings.GetDevice(item.DeviceId);
				changed |= setting.DelayMilliseconds != item.DelayMilliseconds;
				setting.DelayMilliseconds = item.DelayMilliseconds;
			}
		}
		_loading = loading;
		ShowSync();
		return changed;
	}

	/// <summary>
	/// Shows what the audio delay for video players is based on, how long after the picture each playing device and listener is heard
	/// with it, how they go with each player’s own, and the source that the lags recommend. One being typed counts as if it were used.
	/// </summary>
	private void ShowSync()
	{
		DelayBasisBox.SelectedIndex = IsFixed ? 1 : 0;
		// Until a device has had a lag, none is out of sync for having none.
		var playerDelay = _settings.Devices.Any(t => t.LagMilliseconds is not null) ? ShownDelay : null;
		foreach (var item in _items)
		{
			var counts = playerDelay is not null && LagAlignment.IsPlaying(item);
			item.ShowSync(counts ? LagAlignment.Sync(item, playerDelay!.Value) : null, needsLag: counts);
		}
		// No colour while its number is missing, as after a lone minus sign.
		ShowFit(PlayerDelayBox, NumberInBox is null ? null : playerDelay);
		foreach (var player in _players)
			ShowFit(player.Box, playerDelay is null ? null : player.Delay);
		// Not a silent one, which nobody hears, or one without a lag: there is nothing to recommend it for. Nor the source while a
		// fixed delay leaves it out of sync: no other device would be a better one.
		var source = LagAlignment.RecommendedSource(_items, FixedDelay) is { Status: not DeviceStatus.Silent, LagMilliseconds: not null } best
			&& !(FixedDelay is not null && best is { IsSource: true, InSync: false }) ? best : null;
		RecommendedSourceLabel.Visibility = source is null ? Visibility.Collapsed : Visibility.Visible;
		if (source is not null)
			RecommendedSourceText.Text = $"Recommended source: ‘{source.Name}’" + (source.IsSource ? ". It is the source."
				: FixedDelay is not null ? ". With it as the source, fewer devices are out of sync."
				: ", the slowest playing device. With it as the source, video players need "
				+ $"{LagAlignment.ShortestPlayerDelay(_items, source)}\u00a0ms.");

		// The theme’s green while everything is in sync with the delay, yellow while it is also longer than needed, and red while
		// something is out of sync. Black text on these light colours in either theme, as on the status drop-downs.
		void ShowFit(TextBox box, int? delay)
		{
			var colour = (delay is { } shown ? LagAlignment.Check(_items, shown) : PlayerFit.Unknown) switch
			{
				PlayerFit.InSync => "ColorActive",
				PlayerFit.Longer => "ColorOver",
				PlayerFit.OutOfSync => "ColorRecord",
				_ => null,
			};
			if (colour is null)
			{
				foreach (var property in new[] { BackgroundProperty, ForegroundProperty, BorderThicknessProperty, PaddingProperty })
					box.ClearValue(property);
				return;
			}
			box.SetResourceReference(BackgroundProperty, colour);
			box.Foreground = Brushes.Black;
			// The theme draws a line in its own colours round a box the user can type in: none here, as round a drop-down. Its pixel
			// goes to the room beside the number, which stays where it is.
			box.BorderThickness = default;
			box.Padding = new(3, 0, 3, 0);
		}
	}

	#endregion

	#region Typing

	/// <summary>
	/// Runs out a second after the last key in the audio delay’s box, or in a Lag or Delay box of the list: what is typed is used
	/// then.
	/// </summary>
	private readonly DispatcherTimer _typingTimer;

	/// <summary>The Lag or Delay box of the list that the user types in, until its row has the number.</summary>
	private TextBox? _typedInList;

	/// <summary>Uses what the user has typed, if it waits: once they have stopped typing, or before whatever depends on it.</summary>
	private void UseTyped()
	{
		_typingTimer.Stop();
		UseTypedInList();
		UseTypedDelay();
	}

	/// <summary>
	/// Leaving a box uses what is typed at once, as Enter does. Without a number, the one in use comes back. Neither the box’s own
	/// menu nor another program counts as leaving it.
	/// </summary>
	private void NumberBox_LostFocus(object sender, RoutedEventArgs e)
	{
		UseTyped();
		if (sender == PlayerDelayBox)
			ShowPlayerDelay();
		else
			((TextBox)sender).GetBindingExpression(TextBox.TextProperty).UpdateTarget();
	}

	/// <summary>
	/// A lag or delay typed in the list waits for the next key too, so that no device is lined up with half a number. An emptied box
	/// waits for its new number, or until the user leaves it.
	/// </summary>
	private void ListNumberBox_TextChanged(object sender, TextChangedEventArgs e)
	{
		var box = (TextBox)sender;
		// Not when the row itself has got another number.
		if (box.GetBindingExpression(TextBox.TextProperty) is not { IsDirty: true })
			return;
		_typedInList = box;
		_typingTimer.Stop();
		if (box.Text.Length > 0)
			_typingTimer.Start();
	}

	/// <summary>Enter uses the number typed in the list at once; Escape puts the row’s back. The keyboard stays in the box.</summary>
	private void ListNumberBox_KeyDown(object sender, KeyEventArgs e)
	{
		if (e.Key != Key.Enter && e.Key != Key.Escape)
			return;
		e.Handled = true;
		if (e.Key == Key.Enter)
		{
			UseTyped();
			return;
		}
		_typingTimer.Stop();
		_typedInList = null;
		((TextBox)sender).GetBindingExpression(TextBox.TextProperty).UpdateTarget();
	}

	/// <summary>Gives the row the lag or delay typed in the list, if there is one, and says so when no row can have that number.</summary>
	private void UseTypedInList()
	{
		if (_typedInList is not { } box)
			return;
		_typedInList = null;
		var text = box.Text;
		box.GetBindingExpression(TextBox.TextProperty).UpdateSource();
		// The boxes’ names in the markup: LagTextBox and DelayTextBox.
		var (name, most) = box.Name == "LagTextBox" ? ("lag", LagAlignment.MostLagMilliseconds) : ("delay", LagAlignment.MostDelayMilliseconds);
		if (int.TryParse(text, out var number) && (number < 0 || number > most))
			Tell(MessageBoxImage.Warning, $"A {name} can be 0 to {most}\u00a0ms.");
	}

	#endregion
}
