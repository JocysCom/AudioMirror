using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using JocysCom.AudioMirror.Audio;

namespace JocysCom.AudioMirror;

/// <summary>
/// The list of playback devices and listeners. While Audio Mirror runs, it copies the source’s sound to every enabled one: nothing
/// else starts or stops the copying.
/// </summary>
public partial class MainWindow : Window
{
	private readonly AppSettings _settings;
	private readonly DefaultDevices _defaults;
	/// <summary>The list’s rows: the playback devices, then the listeners, connected or away.</summary>
	private readonly ObservableCollection<DeviceItem> _items = new();
	private readonly DispatcherTimer _statusTimer;
	private readonly DispatcherTimer _deviceTimer;
	private readonly DispatcherTimer _volumeTimer;
	/// <summary>Devices whose volume or mute the user changed, which <see cref="SendVolumes"/> gives to Windows.</summary>
	private readonly HashSet<DeviceItem> _volumeChanges = new();

	/// <summary>Runs from when volumes were last sent to Windows; null before the first time.</summary>
	private Stopwatch? _sinceVolumesSent;

	private List<PlaybackDevice> _devices = new();
	/// <summary>The source when the list was last filled, so that a new source can swap statuses with it.</summary>
	private string? _sourceId;
	private MirrorEngine? _engine;
	/// <summary>True while the program, not the user, sets values in the list and the check boxes: their change handlers then do nothing.</summary>
	private bool _loading;
	/// <summary>The window has closed: what was under way, as the lag window, starts nothing again.</summary>
	private bool _closed;

	/// <summary>
	/// Fills the window with the settings and the devices, and starts to copy and to listen. The window tests leave this constructor
	/// out, as it uses the PC’s real devices: what changes here has to change in their Stage.cs too, which also reaches private
	/// members by name.
	/// </summary>
	/// <param name="settings">The settings, which the tray manager watches too.</param>
	/// <param name="logFiles">The log’s files, which also save a crash.</param>
	internal MainWindow(AppSettings settings, LogFiles logFiles)
	{
		InitializeComponent();
		Title = AppTitle;
		AppTheme.Attach(this);
		FitText();
		_players = GetPlayers();
		AddHelp();
		_settings = settings;
		_logFiles = logFiles;
		DevicesGrid.ItemsSource = _items;
		_loading = true;
		InitOptions();
		InitLog();
		AutoConfigureCheckBox.IsChecked = _settings.AutoConfigure;
		ShowPlayerDelay();
		_loading = false;
		if (MeasureWindow.SwitchOffLeftOn(_settings) is { } switchedOff)
			Tell(MessageBoxImage.Information, switchedOff);
		// These two start at once and tick from when the window’s message loop runs.
		_statusTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (s, e) => StatusTimer_Tick(), Dispatcher);
		// Devices plugged in or out, a new Windows default, and a player closed, are noticed without a refresh button.
		_deviceTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (s, e) =>
		{
			CheckDevices();
			WatchAwaitedPlayers();
		}, Dispatcher);
		// This one runs only while volume changes wait to be sent.
		_volumeTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(100) };
		_volumeTimer.Tick += (s, e) => SendVolumes();
		// And this one only while the user types a lag or a delay.
		_typingTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(1) };
		_typingTimer.Tick += (s, e) => UseTyped();
		// Makes the source the Windows default again, before the list reads the default.
		_defaults = new DefaultDevices(_settings, new WindowsDefaults(), SaveSettings);
		LoadDevices(TryGetPlaybackDevices() ?? new());
		InitListeners();
		UpdateCopying();
		ShowStatus();
		QueueAutoConfigure();
	}

	/// <summary>
	/// Shows what the copies are doing and, while the window is open, each device’s volume: it can change outside Audio Mirror,
	/// from a headset’s buttons or Windows’ own volume.
	/// </summary>
	private void StatusTimer_Tick()
	{
		ShowStatus();
		LengthenDelays(ListenerStatuses);
		LogChanges();
		if (IsShown)
			ShowVolumes();
	}

	/// <summary>The window is on the screen: neither minimized nor waiting in the notification area.</summary>
	private bool IsShown => IsVisible && WindowState != WindowState.Minimized;

	#region Devices

	/// <summary>
	/// Shows these playback devices in the list: the Windows default as the source, the others with their saved settings. The row of
	/// a device that is as it was stays, with whatever the user is doing there, and so do the listeners’ rows, after them.
	/// </summary>
	private void LoadDevices(List<PlaybackDevice> devices)
	{
		_loading = true;
		_devices = devices;
		var source = GetSource();
		var save = false;
		if (_sourceId is not null && source is not null && source.Id != _sourceId)
		{
			_settings.ChangeSource(_sourceId, source.Id);
			save = true;
		}
		_sourceId = source?.Id;
		foreach (var row in _items.Where(i => !i.IsListener && !_devices.Any(d => IsRowOf(i, d))).ToList())
			RemoveRow(row);
		for (var i = 0; i < _devices.Count; i++)
		{
			var device = _devices[i];
			var setting = _settings.GetDevice(device.Id);
			setting.Name = device.Name;
			var status = device.IsDefault ? (setting.Silent ? DeviceStatus.Silent : DeviceStatus.Source)
				: setting.Enabled ? DeviceStatus.Enabled
				: DeviceStatus.Disabled;
			var row = FindRow(device.Id);
			if (row is null)
				AddRow(i, row = new DeviceItem(device.Id, device.Name, status, setting.DelayMilliseconds));
			else if (_items.IndexOf(row) is var at && at != i)
				_items.Move(at, i);
			// In a row that stays, the status chosen there goes back when Windows refused the new source.
			row.Status = status;
			row.DelayMilliseconds = setting.DelayMilliseconds;
			row.LagMilliseconds = setting.LagMilliseconds;
		}
		save |= AlignDevices();
		_loading = false;
		if (save)
			SaveSettings();
		ShowVolumes();
		ShowDeviceSettings();
	}

	/// <summary>Whether a row shows this device as it is now: neither a row’s name nor whether it is the source ever changes.</summary>
	private static bool IsRowOf(DeviceItem row, PlaybackDevice device)
		=> row.DeviceId == device.Id && row.Name == device.Name && row.IsSource == device.IsDefault;

	/// <summary>The row of a device or listener; null when it has none.</summary>
	private DeviceItem? FindRow(string id) => _items.FirstOrDefault(i => i.DeviceId == id);

	private void AddRow(int index, DeviceItem row)
	{
		row.PropertyChanged += Item_PropertyChanged;
		_items.Insert(index, row);
	}

	private void RemoveRow(DeviceItem row)
	{
		row.PropertyChanged -= Item_PropertyChanged;
		_items.Remove(row);
	}

	/// <summary>
	/// Shows each device’s effects setting and its microphone’s state, and the default devices on the Options tab, as Windows has
	/// them: Windows’ own sound settings can change them too.
	/// </summary>
	private void ShowDeviceSettings()
	{
		List<RecordingDevice> recordings;
		try
		{
			recordings = AudioDevices.GetRecordingDevices();
		}
		catch (Exception ex) when (AudioDevices.IsDeviceError(ex))
		{
			// Windows’ audio is changing, as when a device is plugged in: the next check reads it again.
			return;
		}
		_loading = true;
		foreach (var item in _items)
		{
			var device = _devices.FirstOrDefault(d => d.Id == item.DeviceId);
			if (device is null)
				continue;
			try
			{
				item.EffectsOn = AudioDevices.GetEffects(item.DeviceId);
			}
			catch (Exception ex) when (AudioDevices.IsDeviceError(ex))
			{
				// Unplugged since the list was filled: the device check takes it off the list.
			}
			item.ShowMicrophones(AudioDevices.GetOwnMicrophones(device, recordings));
		}
		_loading = false;
		ShowDefaults();
	}

	/// <summary>
	/// Shows each device’s volume and mute as Windows has them. Not while the user’s changes wait to be sent, or for half a
	/// second after: a device that keeps its volume in steps reads back a slightly different level, which would move the
	/// slider being dragged.
	/// </summary>
	private void ShowVolumes()
	{
		if (_volumeChanges.Count > 0 || _sinceVolumesSent?.ElapsedMilliseconds < 500)
			return;
		_loading = true;
		// A listener’s volume is its own device’s.
		foreach (var item in _items.Where(i => !i.IsListener))
		{
			try
			{
				var (level, muted) = AudioDevices.GetVolume(item.DeviceId);
				item.Volume = level * 100.0;
				item.Muted = muted;
			}
			catch (Exception ex) when (AudioDevices.IsDeviceError(ex))
			{
				// Unplugged since the list was filled: the device check takes it off the list.
			}
		}
		_loading = false;
	}

	/// <summary>The device whose sound is copied: the Windows default, which players play to.</summary>
	private PlaybackDevice? GetSource()
		=> _devices.FirstOrDefault(d => d.IsDefault);

	private void CheckDevices()
	{
		var devices = TryGetPlaybackDevices();
		if (devices is null)
			return;
		var sourceConnected = _defaults.TakeConnectedSource(devices);
		if (sourceConnected)
			devices = TryGetPlaybackDevices() ?? devices;
		// One was added, removed or renamed, or the Windows default is another.
		if (!devices.SequenceEqual(_devices))
		{
			// The devices still have the statuses that go with the source connected again, so none are swapped.
			if (sourceConnected)
				_sourceId = null;
			var connected = devices.Any(d => _devices.All(known => known.Id != d.Id));
			LoadDevices(devices);
			UpdateCopying();
			// Not when one is gone, or the user chose another default in Windows.
			if (connected)
				QueueAutoConfigure();
		}
		else if (IsShown)
		{
			ShowDeviceSettings();
		}
	}

	/// <summary>
	/// The playback devices, or null while Windows’ audio is changing and cannot list them, as when its audio service restarts
	/// after a driver update: the next check lists them again.
	/// </summary>
	private static List<PlaybackDevice>? TryGetPlaybackDevices()
	{
		try
		{
			return AudioDevices.GetPlaybackDevices();
		}
		catch (Exception ex) when (AudioDevices.IsDeviceError(ex))
		{
			return null;
		}
	}

	private void Item_PropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (_loading || sender is not DeviceItem item)
			return;
		// Just enabled, or with another lag, it may be out of sync.
		var configure = false;
		switch (e.PropertyName)
		{
			case nameof(DeviceItem.Status) when item.IsSource:
				// Heard or silent, it stays the source: only what is lined up changes.
				_settings.GetDevice(item.DeviceId).Silent = item.Status == DeviceStatus.Silent;
				AlignDevices();
				break;
			case nameof(DeviceItem.Status) when item.Status is DeviceStatus.Source or DeviceStatus.Silent:
				// Once the drop-down that chose it is done: a new source fills the list again.
				Dispatcher.BeginInvoke(new Action(() => MakeSource(item)));
				return;
			case nameof(DeviceItem.Status):
				configure = item.Status == DeviceStatus.Enabled;
				_settings.GetDevice(item.DeviceId).Enabled = configure;
				AlignDevices();
				break;
			case nameof(DeviceItem.LagMilliseconds):
				configure = true;
				_settings.GetDevice(item.DeviceId).LagMilliseconds = item.LagMilliseconds;
				AlignDevices();
				break;
			case nameof(DeviceItem.DelayMilliseconds):
				_settings.GetDevice(item.DeviceId).DelayMilliseconds = item.DelayMilliseconds;
				break;
			case nameof(DeviceItem.Volume):
				// The slider at 0 mutes the device, and moving it up unmutes it, as in Windows.
				item.Muted = item.Volume == 0;
				QueueVolume(item);
				return;
			case nameof(DeviceItem.Muted):
				QueueVolume(item);
				return;
			case nameof(DeviceItem.EffectsOn):
				SetEffects(item);
				return;
			case nameof(DeviceItem.MicrophoneOn):
				SetMicrophones(item);
				return;
			case nameof(DeviceItem.Problem) when _cellUnderMouse is { } cell && cell.DataContext == item:
				ShowListHelp(cell.Column, item);
				return;
			default:
				return;
		}
		// Before the settings are saved: a listener’s shorter delay also becomes the least it can have.
		UpdateCopying();
		SaveSettings();
		if (configure)
			QueueAutoConfigure(shorten: e.PropertyName == nameof(DeviceItem.LagMilliseconds));
	}

	/// <summary>Turns the device’s audio enhancements on or off in Windows, which keeps the choice.</summary>
	private void SetEffects(DeviceItem item)
	{
		try
		{
			AudioDevices.SetEffects(item.DeviceId, item.EffectsOn);
		}
		catch (Exception ex) when (AudioDevices.IsDeviceError(ex))
		{
			Tell(MessageBoxImage.Error, $"Windows did not change the effects of ‘{item.Name}’: {AudioDevices.Explain(ex)}");
		}
		// What Windows has now, once the check box has finished changing.
		Dispatcher.BeginInvoke(new Action(ShowDeviceSettings));
	}

	/// <summary>Enables or disables the device’s microphones in Windows, as its Recording tab does.</summary>
	private void SetMicrophones(DeviceItem item)
	{
		try
		{
			_defaults.KeepRecording();
			foreach (var id in item.MicrophoneIds)
				AudioDevices.SetEnabled(id, item.MicrophoneOn);
		}
		catch (Exception ex) when (AudioDevices.IsDeviceError(ex))
		{
			Tell(MessageBoxImage.Error, $"Windows did not change the microphone of ‘{item.Name}’: {AudioDevices.Explain(ex)}");
		}
		Dispatcher.BeginInvoke(new Action(ShowDeviceSettings));
	}

	/// <summary>Mutes or unmutes the device, as the speaker button beside Windows’ volume sliders does.</summary>
	private void MuteButton_Click(object sender, RoutedEventArgs e)
	{
		if ((sender as FrameworkElement)?.DataContext is DeviceItem item)
			item.Muted = !item.Muted;
	}

	private void QueueVolume(DeviceItem item)
	{
		_volumeChanges.Add(item);
		_volumeTimer.Start();
	}

	/// <summary>
	/// Gives Windows the volumes and mute states the user chose, at most every 100 ms. A dragged slider changes many times a
	/// second, and a device with a volume control of its own, such as a Bluetooth transmitter, passes each change on to the
	/// headphones. Windows keeps the volumes; Audio Mirror stores none of its own.
	/// </summary>
	private void SendVolumes()
	{
		_volumeTimer.Stop();
		foreach (var item in _volumeChanges)
		{
			try
			{
				AudioDevices.SetVolume(item.DeviceId, (float)(item.Volume / 100), item.Muted);
			}
			catch (Exception ex) when (AudioDevices.IsDeviceError(ex))
			{
				Tell(MessageBoxImage.Error, $"Windows did not change the volume of ‘{item.Name}’: {AudioDevices.Explain(ex)}");
			}
		}
		_volumeChanges.Clear();
		_sinceVolumesSent = Stopwatch.StartNew();
	}

	/// <summary>
	/// Makes the device the Windows default, so players switch to it, and copies its sound from then on: silent when its row
	/// chose Silent, otherwise heard, as when CONFIGURE chose it.
	/// </summary>
	/// <returns>False when Windows kept another default, which the panel says.</returns>
	private bool MakeSource(DeviceItem item)
	{
		string? problem = null;
		try
		{
			_defaults.SetSource(item.DeviceId);
			_settings.GetDevice(item.DeviceId).Silent = item.Status == DeviceStatus.Silent;
		}
		catch (Exception ex) when (AudioDevices.IsDeviceError(ex))
		{
			problem = AudioDevices.Explain(ex);
		}
		// Filled again even when Windows refused, so the row shows its old status again.
		LoadDevices(TryGetPlaybackDevices() ?? _devices);
		UpdateCopying();
		ShowStatus();
		if (_sourceId == item.DeviceId)
			return true;
		Tell(MessageBoxImage.Error, $"Windows did not make ‘{item.Name}’ the default" + (problem is null ? "." : $": {problem}"));
		return false;
	}

	#endregion

	#region Copying

	/// <summary>
	/// Copies the source’s sound to the enabled devices and the listeners, and stops while there are none. Only another source
	/// starts everything afresh: a device that comes or goes, or a new delay, leaves the others playing on.
	/// </summary>
	private void UpdateCopying()
	{
		// Not with an audio delay being typed: using it, or taking it back, updates the copying.
		if (TypedDelay is not null)
			return;
		UpdateListeners();
		var source = GetSource();
		var targets = _items.Where(i => i.Status == DeviceStatus.Enabled && !i.IsListener)
			.Select(i => new TargetConfig(i.DeviceId, i.DelayMilliseconds)).ToList();
		// While listening in browsers the source is recorded even with no device enabled: a listener may join at any moment.
		var listeners = _listenerHub is { IsRunning: true } ? _listenerHub : null;
		if (source is null || targets.Count == 0 && listeners is null)
		{
			StopCopying();
			return;
		}
		if (_engine?.SourceId == source.Id)
		{
			_engine.Set(targets, listeners);
			return;
		}
		StopCopying();
		_engine = new MirrorEngine(source.Id, targets, listeners);
		_engine.Start();
	}

	private void StopCopying()
	{
		_engine?.Dispose();
		_engine = null;
	}

	/// <summary>
	/// After a change to what plays, or to how late: lines everything up again, gives the copies and listeners their delays, and saves
	/// the settings. These come last, as a listener’s shorter delay also becomes the least it can have.
	/// </summary>
	private void ApplyChanges()
	{
		AlignDevices();
		UpdateCopying();
		SaveSettings();
	}

	/// <summary>Shows what each copy and listener is doing, and what keeps the source from being recorded.</summary>
	private void ShowStatus()
	{
		var statuses = ListenerStatuses.Concat(_engine?.GetStatus() ?? Array.Empty<TargetStatus>()).ToList();
		foreach (var item in _items)
		{
			var copy = item.IsSource ? null : statuses.FirstOrDefault(s => s.DeviceId == item.DeviceId);
			item.ShowStatus(copy, item.IsSource ? _engine?.SourceProblem : copy?.Problem);
		}
	}

	#endregion

	#region Window

	/// <summary>The program’s name, version and build date, which tell one copy of it from another.</summary>
	internal static string AppTitle { get; } = $"Jocys.com Audio Mirror {typeof(MainWindow).Assembly.GetName().Version} • {GetBuildDate()}";

	private static string GetBuildDate()
		=> typeof(MainWindow).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
			.FirstOrDefault(a => a.Key == "BuildDate")?.Value ?? "";

	/// <summary>The least width in the markup of each of the list’s columns, and the window’s least size there.</summary>
	private Dictionary<DataGridColumn, double>? _leastWidths;
	private Size _leastSize;

	/// <summary>The window’s size with Windows’ usual text, and the size it was given last, which the user may have changed since.</summary>
	private Size _usualSize;
	private Size _fittedSize;

	/// <summary>How much wider and taller than Windows’ usual text the window’s was then.</summary>
	private (double X, double Y) _textScale = (1, 1);

	/// <summary>
	/// Gives the list’s columns and the window the room that their text needs: the sizes in the markup are for Windows’ usual one. The
	/// window grows with larger text, up to the size of its screen, and takes its size back with smaller text. Maximized, it has the
	/// new size once it is not.
	/// </summary>
	private void FitText()
	{
		if (_leastWidths is null)
		{
			_leastWidths = DevicesGrid.Columns.ToDictionary(c => c, c => c.MinWidth);
			_leastSize = new Size(MinWidth, MinHeight);
		}
		foreach (var column in DevicesGrid.Columns)
		{
			column.MinWidth = AppFonts.Fit(_leastWidths[column],
				column == StatusColumn ? "Source (∅)" : column == VolumeColumn ? "100%" : (string)column.Header, this);
			if (!column.Width.IsStar)
				column.Width = column.MinWidth;
		}
		var place = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
		if (place.Size != _fittedSize)
			_usualSize = new Size(place.Width / _textScale.X, place.Height / _textScale.Y);
		_textScale = AppFonts.GetScale(this);
		var screen = GetScreen();
		MinWidth = Math.Min(screen.Width, _leastSize.Width + DevicesGrid.Columns.Sum(c => c.MinWidth) - _leastWidths.Values.Sum());
		MinHeight = Math.Min(screen.Height, Math.Round(_leastSize.Height * _textScale.Y));
		_fittedSize = new Size(Math.Max(MinWidth, Math.Min(screen.Width, Math.Round(_usualSize.Width * _textScale.X))),
			Math.Max(MinHeight, Math.Min(screen.Height, Math.Round(_usualSize.Height * _textScale.Y))));
		(Width, Height) = (_fittedSize.Width, _fittedSize.Height);
		if (!IsLoaded)
			return;
		Left = Math.Max(screen.Left, Math.Min(place.Left, screen.Right - Width));
		Top = Math.Max(screen.Top, Math.Min(place.Top, screen.Bottom - Height));
	}

	/// <summary>The screen the window is on, without the taskbar: the main one until it is on any.</summary>
	private Rect GetScreen()
	{
		if (PresentationSource.FromVisual(this) is not HwndSource { CompositionTarget: { } target } source)
			return SystemParameters.WorkArea;
		var area = System.Windows.Forms.Screen.FromHandle(source.Handle).WorkingArea;
		return Rect.Transform(new Rect(area.X, area.Y, area.Width, area.Height), target.TransformFromDevice);
	}

	/// <summary>A letter typed where there is nothing to type in presses no button, which WPF would let it do: that takes Alt.</summary>
	protected override void OnTextInput(TextCompositionEventArgs e)
	{
		base.OnTextInput(e);
		// With Alt there is no text: the letter is in SystemText then.
		e.Handled |= e.Text.Length > 0;
	}

	protected override void OnClosed(EventArgs e)
	{
		_closed = true;
		_statusTimer.Stop();
		_deviceTimer.Stop();
		// A number typed a moment ago has been saved as its box lost the focus, but nothing is configured any more.
		_autoConfigure?.Abort();
		SendVolumes();
		StopListeners();
		StopCopying();
		_defaults.GiveBack();
		// A log without this line at its end tells that Windows or the user ended the program.
		LogPanel.Add("Audio Mirror closed.");
		_logFiles.Finish();
		base.OnClosed(e);
	}

	#endregion

	#region Settings

	private void SaveSettings()
	{
		if (_settings.TrySave() is { } problem)
			Tell(MessageBoxImage.Error, $"Settings not saved: {problem}");
	}

	#endregion
}
