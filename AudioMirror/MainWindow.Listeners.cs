using System.Globalization;
using System.Net;
using System.Windows;
using System.Windows.Threading;
using JocysCom.AudioMirror.Audio;
using JocysCom.AudioMirror.Network;

namespace JocysCom.AudioMirror;

/// <summary>
/// The window’s part for listening in browsers over the local network: the controls for it below the list, and a row for each
/// device that may listen, which lines up with the devices as they do while it is connected, and is greyed while it is away.
/// Audio Mirror listens only where Windows Firewall lets devices on the network reach it, and on a public network only once the
/// user allowed that network.
/// </summary>
public partial class MainWindow
{
	/// <summary>The most forgotten devices whose settings are kept, for when they are let in again.</summary>
	private const int ForgottenKept = 20;

	/// <summary>Listening in browsers: null until first switched on.</summary>
	private ListenerHub? _listenerHub;

	/// <summary>
	/// The network that browsers connect through, and what Windows and the user let its devices do; null while listening is off, or
	/// the PC is on no local network.
	/// </summary>
	private ListenerNetwork? _network;

	/// <summary>Notices another network, or Windows treating the network differently, while listening is on.</summary>
	private DispatcherTimer _networkTimer = null!;

	/// <summary>A change that needs Windows’ permission is being made: the controls for listening wait for it.</summary>
	private bool _changingNetwork;

	/// <summary>Fills the controls for listening, and starts it when the settings say so.</summary>
	private void InitListeners()
	{
		NetworkPanel.AddHelp(InfoPanel.HelpProvider);
		NetworkPanel.SettingsChanged += (s, e) => ApplyListenerSettings();
		NetworkPanel.KeyRequested += (s, key) =>
		{
			_listenerHub?.SetKey(key ?? ListenerKeys.NewAccessKey());
			SaveSettings();
			ShowKnownListeners();
			ShowNetwork();
			Tell(MessageBoxImage.Information,
				"The key is changed: every device needs the QR\u00a0code or the new key to come back.");
		};
		NetworkPanel.KeyProblem += (s, problem) => Tell(MessageBoxImage.Warning, problem);
		NetworkPanel.AllowRequested += (s, e) => AllowNetwork();
		NetworkPanel.DisallowRequested += (s, e) => DisallowNetwork();
		NetworkPanel.CategoryRequested += (s, category) => ChangeNetworkCategory(category);
		_networkTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(5) };
		_networkTimer.Tick += (s, e) => WatchNetwork();
		if (_settings.Listeners.Enabled)
			ApplyListenerSettings();
		else
			ShowNetwork();
	}

	/// <summary>
	/// Starts or stops listening as the settings say and the network allows, on the saved address when the PC still has it,
	/// otherwise on its best one; saves the port it listens on, and the first address, so that the page’s address stays the same.
	/// </summary>
	private void ApplyListenerSettings()
	{
		var settings = _settings.Listeners;
		_network = null;
		if (settings.Enabled)
		{
			if (_listenerHub is null)
			{
				_listenerHub = new ListenerHub(settings);
				_listenerHub.Paired += (s, session) => Dispatcher.BeginInvoke(new Action(() => KeepPaired(session)));
				_listenerHub.Joined += (s, session) => Dispatcher.BeginInvoke(new Action(() => AddListener(session)));
				_listenerHub.Left += (s, session) => Dispatcher.BeginInvoke(new Action(() => RemoveListener(session)));
				_listenerHub.KeysPaused += (s, e) => Dispatcher.BeginInvoke(new Action(() => Tell(MessageBoxImage.Warning,
					$"{ListenerAccess.WrongKeysAllowed} wrong keys were typed: for an hour, only the QR\u00a0code lets new devices in. If it was "
					+ "nobody you know and your key is not ‘Strong’, press ‘New key’.")));
			}
			var address = ChooseAddress();
			// Not a stand-in for a saved address that is away for a while: it would take the saved one’s place.
			if (address is not null && settings.Address.Length == 0)
				settings.Address = address.ToString();
			_network = address is null ? null : ListenerNetwork.Check(address, settings.Port, settings.AllowedNetworks);
			if (_network is { MayListen: true })
			{
				_listenerHub.Start(_network.Address);
				// The saved port was in use, and the firewall may not let devices reach the one taken instead.
				if (_listenerHub.IsRunning && _listenerHub.Port != _network.Port)
					_network = ListenerNetwork.Check(_network.Address, _listenerHub.Port, settings.AllowedNetworks);
			}
			if (_network is not { MayListen: true })
				_listenerHub.Stop();
			_networkTimer.Start();
		}
		else
		{
			_listenerHub?.Stop();
			_networkTimer.Stop();
		}
		ShowKnownListeners();
		SaveSettings();
		UpdateCopying();
		ShowNetwork();
	}

	/// <summary>The saved address when the PC still has it, otherwise its best local one; null when it is on no local network.</summary>
	private IPAddress? ChooseAddress()
	{
		var addresses = LocalNetwork.GetAddresses();
		return addresses.FirstOrDefault(a => a.ToString() == _settings.Listeners.Address) ?? addresses.FirstOrDefault();
	}

	/// <summary>
	/// Starts or stops listening when the PC is on another network, or Windows treats the network differently: as when a laptop
	/// moves from home to a café, or the user changes the network type or the firewall in Windows’ settings.
	/// </summary>
	private void WatchNetwork()
	{
		if (_changingNetwork)
			return;
		NetworkPanel.ShowJoinCode();
		var address = ChooseAddress();
		var network = address is null ? null
			: ListenerNetwork.Check(address, _network?.Port ?? _settings.Listeners.Port, _settings.Listeners.AllowedNetworks);
		if (StateOf(network) != StateOf(_network))
			ApplyListenerSettings();
	}

	/// <summary>What listening depends on: the address, its network and how Windows treats it, and whether devices get through.</summary>
	private static string StateOf(ListenerNetwork? network) => network is null ? ""
		: $"{network.Address} {network.Profile?.Id} {network.Profile?.Category} {network.MayListen} {network.FirewallBlocksAll} {network.Problem}";

	/// <summary>
	/// Lets devices on the network reach Audio Mirror: with Windows’ permission while its firewall blocks them, and on a public
	/// network by remembering this one, so that Audio Mirror listens on it, and on no other public network.
	/// </summary>
	private async void AllowNetwork()
	{
		if (_changingNetwork || _network?.Profile is not { } profile)
			return;
		var id = NetworkProfiles.Text(profile.Id);
		// No rule gets past Block all incoming connections: only the user can turn that off, in Windows Security.
		if (!_network.FirewallAllows && !_network.FirewallBlocksAll
			&& !await RunAdminTask("allow", _network.Address.ToString(), id, Text(_network.Port)))
			return;
		if (profile.Category == NetworkCategory.Public && !_settings.Listeners.AllowedNetworks.Contains(id))
			_settings.Listeners.AllowedNetworks.Add(id);
		ApplyListenerSettings();
	}

	/// <summary>
	/// Stops allowing a public network: Audio Mirror listens there no more. Windows Firewall’s rule stays, as removing it would
	/// need Windows’ permission: with Audio Mirror not listening, it lets nothing in.
	/// </summary>
	private void DisallowNetwork()
	{
		if (_changingNetwork || _network?.Profile is not { } profile)
			return;
		_settings.Listeners.AllowedNetworks.Remove(NetworkProfiles.Text(profile.Id));
		ApplyListenerSettings();
	}

	/// <summary>Makes the network Private or Public with Windows’ permission; made Private, its devices can reach Audio Mirror.</summary>
	private async void ChangeNetworkCategory(NetworkCategory category)
	{
		if (_changingNetwork || _network?.Profile is not { } profile || profile.Category == category)
			return;
		if (await RunAdminTask("category", _network.Address.ToString(), NetworkProfiles.Text(profile.Id), category.ToString(),
			Text(_network.Port)))
			ApplyListenerSettings();
	}

	/// <summary>Makes a change that needs Windows’ permission, in a copy of Audio Mirror, and says why when it is not made.</summary>
	/// <returns>True once the change is made.</returns>
	private async Task<bool> RunAdminTask(params string[] task)
	{
		int? result;
		_changingNetwork = true;
		ShowNetwork();
		try
		{
			result = await AdminTasks.StartAsync(task);
		}
		finally
		{
			_changingNetwork = false;
		}
		if (AdminTasks.Problem(result) is not { } problem)
			return true;
		Tell(MessageBoxImage.Warning, problem);
		ShowNetwork();
		return false;
	}

	private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

	private void ShowNetwork() => NetworkPanel.Show(_settings.Listeners, _listenerHub, _network, LocalNetwork.GetAddresses(), _changingNetwork);

	/// <summary>Stops listening for good, as the window closes: the window no longer hears then that each listener left.</summary>
	private void StopListeners()
	{
		_networkTimer.Stop();
		foreach (var session in _listenerHub?.Connected ?? Array.Empty<ListenerSession>())
			KeepCalmDelay(session);
		SaveSettings();
		_listenerHub?.Dispose();
	}

	/// <summary>Keeps a device that became known, lists it until it connects to listen, and shows the next one-time code.</summary>
	private void KeepPaired(ListenerSession session)
	{
		KeepListener(session);
		SaveSettings();
		ShowKnownListeners();
		NetworkPanel.ShowJoinCode();
		Tell(MessageBoxImage.Information, $"‘{session.Name}’ can listen from now on: tap ‘Listen’ there.");
	}

	/// <summary>Forgets the device, connected or away: its row goes once it is disconnected.</summary>
	private void ForgetButton_Click(object sender, RoutedEventArgs e)
	{
		if ((sender as FrameworkElement)?.DataContext is not DeviceItem item)
			return;
		_listenerHub?.Forget(item.DeviceId);
		SaveSettings();
		ShowKnownListeners();
		Tell(MessageBoxImage.Information, $"‘{item.Name}’ is forgotten: it needs the QR\u00a0code or the key to come back.");
	}

	private void AddListener(ListenerSession session)
	{
		if (session.IsClosed)
			return;
		KeepListener(session);
		// In place of its row while it was away, or of its connection before, as when its page was opened again.
		PlaceListenerRow(NewListenerRow(session.Id, session.Name, isAway: false));
		ApplyChanges();
		Tell(MessageBoxImage.Information, $"‘{session.Name}’ joined to listen.");
		QueueAutoConfigure();
	}

	private void RemoveListener(ListenerSession session)
	{
		// Connected again meanwhile, as when its page was opened again: the row stays for the new connection.
		if (_listenerHub?.Connected.Any(s => s.Id == session.Id) == true
			|| FindRow(session.Id) is not { IsAway: false } row)
			return;
		KeepCalmDelay(session);
		// Greyed in its place while it may still listen, so that it can be forgotten.
		if (KnownListeners.Contains(session.Id))
			PlaceListenerRow(NewListenerRow(session.Id, session.Name, isAway: true));
		else
			RemoveRow(row);
		ApplyChanges();
	}

	/// <summary>
	/// Lets a listener whose network has been calm for long, as once its headphones share no radio with its Wi-Fi, start with less
	/// delay next time.
	/// </summary>
	private void KeepCalmDelay(ListenerSession session)
	{
		var setting = _settings.GetDevice(session.Id);
		setting.LeastDelayMilliseconds = Math.Min(setting.LeastDelayMilliseconds, session.CalmDelay ?? int.MaxValue);
	}

	/// <summary>The devices that may listen, while listening is on: each has a row, greyed while it is away.</summary>
	private IEnumerable<string> KnownListeners
		=> _settings.Listeners.Enabled ? _settings.Listeners.Known.Select(k => k.Id) : Enumerable.Empty<string>();

	/// <summary>
	/// Lists each device that may listen but is not connected, greyed, so that it can be forgotten; takes off the rows of those
	/// forgotten, and all of them while listening is off.
	/// </summary>
	private void ShowKnownListeners()
	{
		var known = KnownListeners.ToList();
		foreach (var row in _items.Where(i => i.IsAway && !known.Contains(i.DeviceId)).ToList())
			RemoveRow(row);
		foreach (var id in known.Where(id => _items.All(i => i.DeviceId != id)))
		{
			// Named as when it last listened, or as the page names a device it knows nothing of.
			var name = _settings.FindDevice(id)?.Name;
			PlaceListenerRow(NewListenerRow(id, string.IsNullOrEmpty(name) ? ListenerSession.DescribeDevice("") : name!, isAway: true));
		}
	}

	/// <summary>
	/// Keeps the listener’s settings with the latest, and its name: a new one is Enabled, as a device the user let in is there to
	/// listen. Every device that may listen keeps its settings; of the forgotten ones, only the latest to join do.
	/// </summary>
	private void KeepListener(ListenerSession session)
	{
		var setting = _settings.FindDevice(session.Id);
		if (setting is null)
		{
			setting = _settings.GetDevice(session.Id);
			setting.Enabled = true;
		}
		else
		{
			// Last, as the latest to join: once forgotten, those that joined longest ago go first.
			_settings.Devices.Remove(setting);
			_settings.Devices.Add(setting);
		}
		var forgotten = _settings.Devices.Where(t => t.DeviceId.StartsWith(ListenerSession.IdPrefix, StringComparison.Ordinal)
			&& _settings.Listeners.Known.All(k => k.Id != t.DeviceId));
		foreach (var old in forgotten.Reverse().Skip(ForgottenKept).ToList())
			_settings.Devices.Remove(old);
		setting.Name = session.Name;
	}

	/// <summary>
	/// A listener’s row with its saved settings. Disabled when there are none, as in the settings of an older version, which kept
	/// only those of the latest 20: it gets new ones as it joins.
	/// </summary>
	private DeviceItem NewListenerRow(string id, string name, bool isAway)
	{
		var setting = _settings.FindDevice(id) ?? new DeviceSetting();
		return new DeviceItem(id, name, setting.Enabled ? DeviceStatus.Enabled : DeviceStatus.Disabled, setting.DelayMilliseconds,
			isListener: true, isAway)
		{
			LagMilliseconds = setting.LagMilliseconds,
			LeastDelayMilliseconds = setting.LeastDelayMilliseconds,
		};
	}

	/// <summary>Puts the listener’s row in place of the one it had, so that it keeps its place in the list, or last.</summary>
	private void PlaceListenerRow(DeviceItem row)
	{
		var old = FindRow(row.DeviceId);
		var index = old is null ? _items.Count : _items.IndexOf(old);
		if (old is not null)
			RemoveRow(old);
		AddRow(index, row);
	}

	/// <summary>
	/// Tells the hub whether each listener plays, and its delay, after every change to either. A delay typed below the least one
	/// becomes the least one here, so the settings are saved after this.
	/// </summary>
	private void UpdateListeners()
	{
		foreach (var item in _items.Where(i => i.IsListener))
		{
			// The user typed a shorter delay: it stands until the listener’s sound runs out again.
			if (item.DelayMilliseconds < item.LeastDelayMilliseconds)
				SetLeastDelay(item, item.DelayMilliseconds);
			_listenerHub?.SetChoice(item.DeviceId, item.Status == DeviceStatus.Enabled, item.DelayMilliseconds);
		}
	}

	/// <summary>What each connected listener is doing.</summary>
	private TargetStatus[] ListenerStatuses => _listenerHub?.GetStatus() ?? Array.Empty<TargetStatus>();

	/// <summary>Gives a listener whose sound keeps running out the delay that keeps it whole.</summary>
	private void LengthenDelays(IReadOnlyList<TargetStatus> listeners)
	{
		if (_measuring)
			return;
		DeviceItem? late = null;
		foreach (var status in listeners)
		{
			if (FindRow(status.DeviceId) is not { } item
				|| status.LeastDelayMilliseconds <= item.LeastDelayMilliseconds)
				continue;
			SetLeastDelay(item, status.LeastDelayMilliseconds);
			item.DelayMilliseconds = Math.Max(item.DelayMilliseconds, item.LeastDelayMilliseconds);
			late = item;
		}
		if (late is null)
			return;
		ApplyChanges();
		Tell(MessageBoxImage.Information, $"‘{late.Name}’ kept running out of sound: its delay is now at least "
			+ $"{late.LeastDelayMilliseconds}\u00a0ms.");
		QueueAutoConfigure();
	}

	/// <summary>Keeps the least delay a listener is lined up with, for when it connects again too.</summary>
	private void SetLeastDelay(DeviceItem item, int milliseconds)
	{
		item.LeastDelayMilliseconds = milliseconds;
		_settings.GetDevice(item.DeviceId).LeastDelayMilliseconds = milliseconds;
	}
}
