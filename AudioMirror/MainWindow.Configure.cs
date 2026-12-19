using System.Windows;
using System.Windows.Threading;

namespace JocysCom.AudioMirror;

/// <summary>
/// The window’s part for CONFIGURE and Auto configure: they bring in sync what is not, with another source, another audio delay for
/// video players, or both. What is in sync stays as it is: a device that comes or goes changes nothing for the others or the players.
/// </summary>
public partial class MainWindow
{
	/// <summary>The open players that Auto configure waits for: each needs another audio delay once it is closed.</summary>
	private List<VideoPlayer> _awaited = new();

	/// <summary>The last Auto configure queued.</summary>
	private DispatcherOperation? _autoConfigure;

	/// <summary>
	/// The source and the audio delay to configure, as little different from those in use as possible; null while nothing has a lag.
	/// </summary>
	/// <param name="shortest">With the largest lag chosen, a delay longer than needed gives way too.</param>
	private (DeviceItem? Source, int PlayerDelay)? GetPlan(bool shortest)
		=> LagAlignment.Plan(_items, _settings.PlayerDelay, _settings.PlayerDelayFixed, shortest);

	/// <summary>
	/// Clears the red marks in one go, and the yellow ones unless the delay is fixed, and says what it did, or what is left for the
	/// user to do.
	/// </summary>
	private void ConfigureButton_Click(object sender, RoutedEventArgs e)
	{
		// Alt+C leaves the focus, and what is typed, in its box.
		UseTyped();
		ReadPlayers();
		if (GetPlan(shortest: true) is not { } plan)
		{
			Tell(MessageBoxImage.Warning, "Measure the lag of each playing device first, or type it: Audio Mirror lines the devices up by "
				+ "their lags.");
			return;
		}
		var players = PlayersToSet(plan);
		if (Configure(plan, players) is not { } results)
			return;
		// Closed, they are set without another press of the button.
		_awaited = _settings.AutoConfigure ? players.Where(p => p.IsOpen).ToList() : new();
		results.AddRange(OutOfSyncNotes());
		if (results.Count == 0)
			results.Add((MessageBoxImage.Information, "Everything is in sync already."));
		Tell(results);
	}

	/// <summary>What stays out of sync with the delay that CONFIGURE found or kept, and what the user can do about it.</summary>
	private List<(MessageBoxImage Image, string Message)> OutOfSyncNotes()
	{
		var notes = new List<(MessageBoxImage Image, string Message)>();
		var source = _items.FirstOrDefault(i => i.IsSource);
		var syncs = _items.ToDictionary(i => i, i => _settings.PlayerDelay is { } delay ? LagAlignment.Sync(i, delay) : null);
		// One found leaves the source early only when a listener is slower than every device: a listener cannot be the source.
		if (source is not null && syncs[source] < -LagAlignment.NoticeableEarlyMilliseconds)
			notes.Add((MessageBoxImage.Warning, FixedDelay is not null
				? $"‘{source.Name}’ is heard {-syncs[source]}\u00a0ms before the picture: nothing can delay the source. Choose "
					+ "‘Source\u00a0(∅)’ if nobody hears it."
				: $"‘{source.Name}’ is still heard {-syncs[source]}\u00a0ms before the picture: a network device is slower, and only "
					+ $"system devices can be the source. Choose ‘Source\u00a0(∅)’ if nobody hears ‘{source.Name}’, or type a shorter "
					+ "delay to leave the network device late."));
		// Only a fixed one can be too short.
		var late = _items.Where(i => syncs[i] > LagAlignment.NoticeableLateMilliseconds).Select(i => $"‘{i.Name}’").ToList();
		if (late.Count > 0)
			notes.Add((MessageBoxImage.Warning, $"Too slow for the fixed delay: {string.Join(", ", late)}. It would have to be "
				+ $"{ShortestDelay}\u00a0ms."));
		var notMeasured = _items.Where(i => LagAlignment.IsPlaying(i) && i.LagMilliseconds is null).Select(i => $"‘{i.Name}’").ToList();
		if (notMeasured.Count > 0)
			notes.Add((MessageBoxImage.Warning, $"Still to measure: {string.Join(", ", notMeasured)}."));
		return notes;
	}

	/// <summary>Keeps the choice, and starts with what is out of sync now.</summary>
	private void AutoConfigureCheckBox_Changed(object sender, RoutedEventArgs e)
	{
		if (_loading)
			return;
		_settings.AutoConfigure = AutoConfigureCheckBox.IsChecked == true;
		SaveSettings();
		QueueAutoConfigure();
	}

	/// <summary>
	/// The user gave a device another lag, so that Auto configure does all that CONFIGURE does: it shortens the delay too, once the
	/// players that have a longer one are closed.
	/// </summary>
	private bool _shorten;

	/// <summary>
	/// Auto configure was to start while the box of the audio delay held something else, being typed: it does once that is used
	/// or taken back.
	/// </summary>
	private bool _heldBack;

	/// <summary>
	/// Runs Auto configure after the present work, and only once for several changes: called after each change that can put a device
	/// out of sync, except the user’s own choice of source, which it could undo.
	/// </summary>
	/// <param name="shorten">The change was another lag, after which a delay longer than needed gives way too.</param>
	private void QueueAutoConfigure(bool shorten = false)
	{
		_autoConfigure?.Abort();
		if (!_settings.AutoConfigure)
			return;
		_shorten |= shorten;
		_autoConfigure = Dispatcher.BeginInvoke(new Action(() => AutoConfigure()));
	}

	/// <summary>
	/// Does what CONFIGURE does, if a device or listener with a lag is out of sync, or the user has just given one its lag. While a
	/// player that needs another audio delay is open, or any player while the source is to change, it changes nothing and waits for
	/// the user to close it: someone may be watching, in sync with the delay it has, and another source would take its sound away.
	/// </summary>
	/// <param name="waited">The players it waited for are closed: they are set however little they are out of sync.</param>
	private void AutoConfigure(bool waited = false)
	{
		// Not over what is being typed, as a lone minus sign: the players it waits for stay awaited meanwhile.
		_heldBack = PlayerDelayBox.Text != PlayerDelayText;
		if (_measuring || _heldBack)
			return;
		_awaited.Clear();
		if (!_settings.AutoConfigure)
			return;
		ReadPlayers();
		var delays = _players.Select(p => p.Delay).Append(_settings.PlayerDelay).OfType<int>();
		// Every player gets a fixed delay, however little its own is out of sync.
		if (!waited && !_shorten && FixedDelay is null
			&& !delays.Any(d => _items.Any(i => LagAlignment.Sync(i, d) is { } sync && LagAlignment.IsNoticeable(sync))))
			return;
		if (GetPlan(_shorten) is not { } plan)
		{
			// Nothing has a lag now: one that comes later shortens the delay only when it asks for that itself.
			_shorten = false;
			return;
		}
		var players = PlayersToSet(plan);
		var waitFor = plan.Source is { IsSource: false } ? _players : players.ToArray();
		_awaited = waitFor.Where(p => p.IsOpen).ToList();
		if (_awaited.Count > 0)
		{
			Tell(MessageBoxImage.Information, $"‘Auto configure’ waits until you close {string.Join(" and ", _awaited.Select(p => p.Name))}.");
			return;
		}
		_shorten = false;
		// Nothing to say when nothing can be better, as while a listener is slower than every device.
		if (Configure(plan, players) is not { Count: > 0 } results)
			return;
		// Not when nothing could be done, as when a player could not be set.
		if (results.Any(r => r.Image == MessageBoxImage.Information))
			results.Insert(0, (MessageBoxImage.Information, "Configured automatically."));
		if (FixedDelay is not null)
			results.AddRange(OutOfSyncNotes());
		Tell(results);
	}

	/// <summary>Configures once every player that Auto configure waits for is closed.</summary>
	private void WatchAwaitedPlayers()
	{
		if (_awaited.Count > 0 && !_awaited.Any(p => p.IsOpen))
			AutoConfigure(waited: true);
	}

	/// <summary>
	/// The players found in which something would be out of sync once the plan is carried out; with a fixed delay, each that has
	/// another one.
	/// </summary>
	private List<VideoPlayer> PlayersToSet((DeviceItem? Source, int PlayerDelay) plan)
		=> _players.Where(p => p.Delay is { } delay && delay != plan.PlayerDelay
			&& (FixedDelay is not null || !LagAlignment.Suits(_items, plan.Source, plan.PlayerDelay, delay))).ToList();

	/// <summary>
	/// Makes the plan’s device the source, lines everything up with the plan’s audio delay, and sets it in these players.
	/// </summary>
	/// <returns>What was changed or could not be; null when Windows refused the source, which the panel says.</returns>
	private List<(MessageBoxImage Image, string Message)>? Configure((DeviceItem? Source, int PlayerDelay) plan, List<VideoPlayer> players)
	{
		var results = new List<(MessageBoxImage Image, string Message)>();
		if (plan.Source is { IsSource: false } source)
		{
			if (!MakeSource(source))
				return null;
			results.Add((MessageBoxImage.Information, $"‘{source.Name}’ is the source now."));
		}
		if (_settings.PlayerDelay != plan.PlayerDelay)
		{
			UsePlayerDelay(plan.PlayerDelay, _settings.PlayerDelayFixed);
			results.Add((MessageBoxImage.Information, $"Video players need {plan.PlayerDelay}\u00a0ms."));
		}
		results.AddRange(players.Select(p => p.Set(plan.PlayerDelay)));
		ReadPlayers();
		return results;
	}
}
