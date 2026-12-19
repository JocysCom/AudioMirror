using JocysCom.AudioMirror.Audio;

namespace JocysCom.AudioMirror;

/// <summary>
/// Keeps Windows’ default devices and Audio Mirror’s apart. The source is the Windows default while Audio Mirror runs. When it
/// closes, Windows gets back the defaults it had when Audio Mirror started, and the next start makes the source the default
/// again. A check box on the Options tab turns this off for each of them. A microphone’s effects, which the lag window changes,
/// go back to what they were as well.
/// </summary>
internal sealed class DefaultDevices
{
	/// <summary>The defaults a source takes: for sound and for calls.</summary>
	private static readonly DefaultKind[] SourceKinds = { DefaultKind.Playback, DefaultKind.PlaybackCommunication };

	/// <summary>The defaults that switching a microphone on or off can change.</summary>
	private static readonly DefaultKind[] RecordingKinds = { DefaultKind.Recording, DefaultKind.RecordingCommunication };

	private readonly AppSettings _settings;
	private readonly IWindowsDefaults _windows;
	private readonly Action _save;
	private readonly HashSet<string> _connectedAtStart;
	/// <summary>The devices connected at the last check.</summary>
	private HashSet<string> _connected;
	/// <summary>Those of them that were not connected at the check before.</summary>
	private List<string> _justConnected = new();
	/// <summary>The default recording device before <see cref="SetMicrophone"/>, and what was kept about it; null while unchanged.</summary>
	private (string? Id, List<string> WindowsIds, string? MirrorId, bool Changed)? _beforeMicrophone;

	/// <summary>
	/// Remembers the defaults Windows has, then makes the source the default again. Effects still changed since Audio Mirror last
	/// ran, as after a crash, go back to what they were.
	/// </summary>
	/// <param name="save">Saves the settings.</param>
	public DefaultDevices(AppSettings settings, IWindowsDefaults windows, Action save)
	{
		_settings = settings;
		_windows = windows;
		_save = save;
		_connected = _connectedAtStart = windows.GetConnectedIds();
		foreach (var device in SourceKinds.Concat(RecordingKinds).Select(settings.GetDefault))
		{
			var id = windows.GetDefaultId(device.Kind);
			// Windows did not get its own back when Audio Mirror last ran: it crashed, or the device was not connected. It still
			// gets it back, unless another device has been chosen in Windows since.
			if (device.Changed && (id is null || id == device.MirrorId || device.WindowsIds.Contains(id) && !IsConnected(device.MirrorId)))
				continue;
			device.Changed = false;
			device.WindowsIds = id is null ? new() : new() { id };
		}
		TakeSource(_connectedAtStart);
		GiveBackEffects();
	}

	/// <summary>Makes the device the Windows default for sound and for calls, now and at each start.</summary>
	public void SetSource(string id)
	{
		var devices = SourceKinds.Select(_settings.GetDefault).ToList();
		devices.ForEach(d => d.MirrorId = id);
		Change(devices);
	}

	/// <summary>
	/// Called at each check of the playback devices: makes the source the default again after it is connected, as when headphones
	/// are switched on after Audio Mirror started. It waits one check, as Windows goes back by itself to a device that was its
	/// own default before: that is then no change of Audio Mirror’s, to be undone when it closes.
	/// </summary>
	/// <returns>True when the source was connected since the check before the last one.</returns>
	public bool TakeConnectedSource(IEnumerable<PlaybackDevice> devices)
	{
		var before = _justConnected;
		TakeSource(before);
		var connected = new HashSet<string>(devices.Select(d => d.Id));
		_justConnected = connected.Where(id => !_connected.Contains(id)).ToList();
		_connected = connected;
		return _settings.GetDefault(DefaultKind.Playback).MirrorId is { } source && (before.Contains(source) || _justConnected.Contains(source));
	}

	/// <summary>
	/// Called before a microphone is switched on or off in the list, as Windows may then choose another default recording device. The
	/// lag window does without it: it switches the microphone back itself, and calls <see cref="GiveBackMicrophone"/> as it closes.
	/// </summary>
	public void KeepRecording() => Keep(RecordingKinds.Select(_settings.GetDefault));

	/// <summary>The default recording device Windows has now; null when there is none.</summary>
	public string? RecordingId => _windows.GetDefaultId(DefaultKind.Recording);

	/// <summary>
	/// Makes a microphone the default recording device until <see cref="GiveBackMicrophone"/>: the one selected in the lag window,
	/// while that is open. The one for calls stays as it is.
	/// </summary>
	public void SetMicrophone(string id)
	{
		var device = _settings.GetDefault(DefaultKind.Recording);
		_beforeMicrophone ??= (RecordingId, device.WindowsIds, device.MirrorId, device.Changed);
		device.MirrorId = id;
		Change(new() { device });
	}

	/// <summary>
	/// Gives Windows the default recording device it had before <see cref="SetMicrophone"/>, even when it has gone back to it by
	/// itself: otherwise it would prefer the other one, once that is connected again. A device not connected now waits until
	/// Audio Mirror closes.
	/// </summary>
	public void GiveBackMicrophone()
	{
		if (_beforeMicrophone is not { } before)
			return;
		_beforeMicrophone = null;
		if (!IsConnected(before.Id) || !TrySetDefault(DefaultKind.Recording, before.Id))
			return;
		var device = _settings.GetDefault(DefaultKind.Recording);
		(device.WindowsIds, device.MirrorId, device.Changed) = (before.WindowsIds, before.MirrorId, before.Changed);
		_save();
	}

	/// <summary>Whether the microphone’s effects are on, as Windows has them.</summary>
	public bool GetEffects(string id) => _windows.GetEffects(id);

	/// <summary>Turns the effects of one microphone on or off until <see cref="GiveBackEffects"/>; what they were is saved first.</summary>
	public void SetEffects(string id, bool on)
	{
		var before = _windows.GetEffects(id);
		if (before == on)
			return;
		if (_settings.MicrophoneEffects.All(e => e.DeviceId != id))
		{
			_settings.MicrophoneEffects.Add(new() { DeviceId = id, On = before });
			_save();
		}
		_windows.SetEffects(id, on);
	}

	/// <summary>Gives every microphone changed by <see cref="SetEffects"/> the effects it had before.</summary>
	public void GiveBackEffects()
	{
		if (_settings.MicrophoneEffects.Count == 0)
			return;
		foreach (var before in _settings.MicrophoneEffects.ToList())
		{
			try
			{
				if (_windows.GetEffects(before.DeviceId) != before.On)
					_windows.SetEffects(before.DeviceId, before.On);
				_settings.MicrophoneEffects.Remove(before);
			}
			catch (Exception ex) when (AudioDevices.IsDeviceError(ex))
			{
				// Windows’ audio is not ready, as just after signing in: tried again as Audio Mirror closes, and at its next start.
			}
		}
		_save();
	}

	/// <summary>
	/// Gives Windows its own defaults back, as Audio Mirror closes. A default stays as it is when its check box is not ticked, and
	/// when the device Windows had is not connected any more.
	/// </summary>
	public void GiveBack()
	{
		GiveBackEffects();
		foreach (var device in _settings.Defaults)
		{
			var id = _windows.GetDefaultId(device.Kind);
			var windowsId = GetWindowsId(device);
			var changed = device.Changed || windowsId != id;
			// One chosen in Windows counts as chosen here. While the source is not connected, Windows has only filled in for it.
			if (id is not null && (device.MirrorId is null ? changed : IsConnected(device.MirrorId)))
				device.MirrorId = id;
			if (changed)
				device.Changed = IsRestored(device.Kind) && !TrySetDefault(device.Kind, windowsId);
		}
		_save();
	}

	/// <summary>The default once Audio Mirror has closed, with its check box ticked; null when there is none.</summary>
	public string? GetIdAfterClosing(DefaultKind kind)
		=> GetWindowsId(_settings.GetDefault(kind)) ?? _windows.GetDefaultId(kind);

	/// <summary>The device Windows gets back, or null when it is not connected.</summary>
	private string? GetWindowsId(DefaultDevice device) => GetWindowsIds(device).FirstOrDefault(IsConnected);

	/// <summary>
	/// The devices Windows gets back, the first one connected: until Audio Mirror changes the default, the one Windows had at the
	/// start, then the one it has now. For one connected since the start it is the other way round: Windows itself has gone back
	/// to it, as it does to headphones that were its default before.
	/// </summary>
	private List<string> GetWindowsIds(DefaultDevice device)
	{
		if (device.Changed || _windows.GetDefaultId(device.Kind) is not { } id || device.WindowsIds.Contains(id))
			return device.WindowsIds;
		return _connectedAtStart.Contains(id) ? new(device.WindowsIds) { id } : new(device.WindowsIds.Prepend(id));
	}

	/// <summary>
	/// Makes the source the Windows default for sound and for calls, if it is one of these devices. Only until Audio Mirror
	/// changes the default: after that Windows itself goes back to the source when it is connected again, unless the user has
	/// chosen another one since.
	/// </summary>
	private void TakeSource(ICollection<string> connected)
	{
		var devices = SourceKinds.Select(_settings.GetDefault)
			.Where(d => !d.Changed && IsRestored(d.Kind) && d.MirrorId is { } id && connected.Contains(id) && _windows.GetDefaultId(d.Kind) != id)
			.ToList();
		if (devices.Count == 0)
			return;
		try
		{
			Change(devices);
		}
		catch (Exception ex) when (AudioDevices.IsDeviceError(ex))
		{
			// Unplugged in this moment: the source is then the default Windows has.
		}
	}

	private void Change(List<DefaultDevice> devices)
	{
		Keep(devices);
		foreach (var device in devices)
			_windows.SetDefault(device.Kind, device.MirrorId!);
	}

	/// <summary>Saves what Windows gets back, before a change.</summary>
	private void Keep(IEnumerable<DefaultDevice> devices)
	{
		foreach (var device in devices)
		{
			device.WindowsIds = GetWindowsIds(device);
			device.Changed = device.WindowsIds.Count > 0;
		}
		_save();
	}

	private bool TrySetDefault(DefaultKind kind, string? id)
	{
		if (id is null)
			return false;
		try
		{
			_windows.SetDefault(kind, id);
			return true;
		}
		catch (Exception ex) when (AudioDevices.IsDeviceError(ex))
		{
			return false;
		}
	}

	private bool IsConnected(string? id) => id is not null && _windows.IsConnected(id);

	private bool IsRestored(DefaultKind kind) => kind switch
	{
		DefaultKind.Playback => _settings.RestorePlayback,
		DefaultKind.Recording => _settings.RestoreRecording,
		_ => _settings.RestoreCommunication,
	};
}

/// <summary>
/// Windows’ default devices and effects, as <see cref="DefaultDevices"/> uses them: the tests have their own, so they change none.
/// </summary>
internal interface IWindowsDefaults
{
	/// <inheritdoc cref="AudioDevices.GetConnectedIds"/>
	HashSet<string> GetConnectedIds();

	/// <inheritdoc cref="AudioDevices.IsConnected"/>
	bool IsConnected(string id);

	/// <inheritdoc cref="AudioDevices.GetDefaultId(DefaultKind)"/>
	string? GetDefaultId(DefaultKind kind);

	/// <inheritdoc cref="AudioDevices.SetDefault"/>
	void SetDefault(DefaultKind kind, string id);

	/// <inheritdoc cref="AudioDevices.GetEffects"/>
	bool GetEffects(string id);

	/// <inheritdoc cref="AudioDevices.SetEffects"/>
	void SetEffects(string id, bool on);
}

/// <summary>This PC’s own default devices and effects.</summary>
internal sealed class WindowsDefaults : IWindowsDefaults
{
	public HashSet<string> GetConnectedIds()
	{
		try
		{
			return AudioDevices.GetConnectedIds();
		}
		catch (Exception ex) when (AudioDevices.IsDeviceError(ex))
		{
			// Windows’ audio is not ready, as just after signing in: every device then counts as connected later.
			return new();
		}
	}

	public bool IsConnected(string id) => AudioDevices.IsConnected(id);

	public string? GetDefaultId(DefaultKind kind) => AudioDevices.GetDefaultId(kind);

	public void SetDefault(DefaultKind kind, string id) => AudioDevices.SetDefault(kind, id);

	public bool GetEffects(string id) => AudioDevices.GetEffects(id);

	public void SetEffects(string id, bool on) => AudioDevices.SetEffects(id, on);
}
