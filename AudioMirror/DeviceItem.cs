using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using JocysCom.AudioMirror.Audio;

namespace JocysCom.AudioMirror;

/// <summary>What Audio Mirror does with a playback device.</summary>
public enum DeviceStatus
{
	/// <summary>The Windows default device: players play here, and Audio Mirror copies its sound.</summary>
	Source,

	/// <summary>Plays a copy of the source’s sound.</summary>
	Enabled,

	/// <summary>Not used.</summary>
	Disabled,

	/// <summary>
	/// The source, as <see cref="Source"/> is, but one nobody hears, such as a virtual cable: its lag does not count, and only the
	/// devices and listeners heard are lined up. The drop-downs call it “Source (∅)”.
	/// </summary>
	Silent,
}

/// <summary>
/// A row of the device list: one playback device or browser listening over the network, what Audio Mirror does with it, and what
/// its copy is doing.
/// </summary>
public sealed class DeviceItem : INotifyPropertyChanged
{
	/// <summary>
	/// The source stays the source until another device takes its place, so its row offers no other status: only whether anyone
	/// hears it.
	/// </summary>
	private static readonly DeviceStatus[] SourceChoices = { DeviceStatus.Source, DeviceStatus.Silent };

	/// <summary>Any device can become the source, heard or silent.</summary>
	private static readonly DeviceStatus[] OtherChoices = { DeviceStatus.Source, DeviceStatus.Silent, DeviceStatus.Enabled, DeviceStatus.Disabled };

	/// <summary>A listener plays what the source plays, so it cannot be the source.</summary>
	private static readonly DeviceStatus[] ListenerChoices = { DeviceStatus.Enabled, DeviceStatus.Disabled };

	private DeviceStatus _status;
	private double _volume;
	private bool _muted;
	private bool _effectsOn;
	private bool _hasMicrophone;
	private bool _microphoneOn;
	private string _microphoneNames = "";
	private int _delayMilliseconds;
	private int? _lagMilliseconds;
	private string _buffer = "";
	private string _speed = "";
	private string _dropouts = "";
	private string _sync = "";
	private bool? _inSync;
	private string _problem = "";
	private MessageBoxImage _problemImage;

	/// <param name="isListener">A browser listening over the local network, rather than a playback device.</param>
	/// <param name="isAway">A listener that may listen but is not connected now.</param>
	public DeviceItem(string deviceId, string name, DeviceStatus status, int delayMilliseconds, bool isListener = false,
		bool isAway = false)
	{
		DeviceId = deviceId;
		Name = name;
		_status = status;
		_delayMilliseconds = delayMilliseconds;
		IsSource = status is DeviceStatus.Source or DeviceStatus.Silent;
		IsListener = isListener;
		IsAway = isAway;
		Choices = IsSource ? SourceChoices : isListener ? ListenerChoices : OtherChoices;
	}

	public event PropertyChangedEventHandler? PropertyChanged;

	public string DeviceId { get; }

	public string Name { get; }

	/// <summary>The name, as a screen reader says the row.</summary>
	public override string ToString() => Name;

	/// <summary>The Windows default device, whose sound the other devices play.</summary>
	public bool IsSource { get; }

	/// <summary>A browser listening over the local network: it plays the source’s sound as it is recorded, with no copy’s buffer.</summary>
	public bool IsListener { get; }

	/// <summary>
	/// A listener that may listen but is not connected now: its row keeps its settings for when it comes back, greyed, and only
	/// its Forget works.
	/// </summary>
	public bool IsAway { get; }

	/// <summary>The statuses the row’s drop-down offers.</summary>
	public IReadOnlyList<DeviceStatus> Choices { get; }

	public DeviceStatus Status
	{
		get => _status;
		set => Set(ref _status, value);
	}

	/// <summary>The device’s volume in Windows, from 0 to 100: the user’s choice when set, otherwise as Windows has it.</summary>
	public double Volume
	{
		get => _volume;
		set => Set(ref _volume, value);
	}

	/// <summary>Whether the device is muted in Windows: the user’s choice when set, otherwise as Windows has it.</summary>
	public bool Muted
	{
		get => _muted;
		set => Set(ref _muted, value);
	}

	/// <summary>Whether Windows’ audio enhancements are on for the device: the user’s choice when set, otherwise as Windows has it.</summary>
	public bool EffectsOn
	{
		get => _effectsOn;
		set => Set(ref _effectsOn, value);
	}

	/// <summary>The device has a microphone of its own, as a headset does.</summary>
	public bool HasMicrophone
	{
		get => _hasMicrophone;
		private set => Set(ref _hasMicrophone, value);
	}

	/// <summary>Whether the device’s microphone is enabled: the user’s choice when set, otherwise as Windows has it.</summary>
	public bool MicrophoneOn
	{
		get => _microphoneOn;
		set => Set(ref _microphoneOn, value);
	}

	/// <summary>The names of the device’s microphones, as Windows’ Recording tab lists them.</summary>
	public string MicrophoneNames
	{
		get => _microphoneNames;
		private set => Set(ref _microphoneNames, value);
	}

	/// <summary>The device’s microphones, which <see cref="MicrophoneOn"/> enables and disables together.</summary>
	internal IReadOnlyList<string> MicrophoneIds { get; private set; } = Array.Empty<string>();

	public int DelayMilliseconds
	{
		get => _delayMilliseconds;
		set => Set(ref _delayMilliseconds, Math.Max(0, Math.Min(LagAlignment.MostDelayMilliseconds, value)));
	}

	/// <summary>
	/// The least delay the row is lined up with, in milliseconds: what a listener needs to ride out its network’s hiccups. 0 for a
	/// device, and for a listener that needs none.
	/// </summary>
	public int LeastDelayMilliseconds { get; set; }

	/// <summary>
	/// How long after Windows plays a sound on the device it is heard, in milliseconds, as measured or typed: mostly a
	/// Bluetooth headset’s own buffer, which Windows does not count. From 0 to <see cref="LagAlignment.MostLagMilliseconds"/>, as in
	/// the lag window. Null until measured, or once cleared: the device is then not lined up, and its delay is the user’s to set.
	/// </summary>
	public int? LagMilliseconds
	{
		get => _lagMilliseconds;
		set => Set(ref _lagMilliseconds, value is { } lag ? Math.Max(0, Math.Min(LagAlignment.MostLagMilliseconds, lag)) : null);
	}

	public string Buffer
	{
		get => _buffer;
		private set => Set(ref _buffer, value);
	}

	public string Speed
	{
		get => _speed;
		private set => Set(ref _speed, value);
	}

	public string Dropouts
	{
		get => _dropouts;
		private set => Set(ref _dropouts, value);
	}

	/// <summary>
	/// How long after the picture in video players the device or listener is heard, in milliseconds, with a minus when the sound
	/// comes first; empty while that is not known.
	/// </summary>
	public string Sync
	{
		get => _sync;
		private set => Set(ref _sync, value);
	}

	/// <summary>
	/// True while too close to the picture for most people to notice, false while not, or while it plays and has no lag; null while
	/// there is nothing to tell.
	/// </summary>
	public bool? InSync
	{
		get => _inSync;
		private set => Set(ref _inSync, value);
	}

	/// <summary>Why the device does not play though it should, or empty.</summary>
	public string Problem
	{
		get => _problem;
		private set
		{
			if (Set(ref _problem, value))
				PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasProblem)));
		}
	}

	public bool HasProblem => _problem.Length > 0;

	/// <summary>The icon for <see cref="Problem"/>: an error, a warning while it only waits for Windows or the user, or none.</summary>
	public MessageBoxImage ProblemImage
	{
		get => _problemImage;
		private set => Set(ref _problemImage, value);
	}

	/// <summary>Shows what the device’s copy is doing, if it has one, and the problem that keeps the device from playing, if any.</summary>
	internal void ShowStatus(TargetStatus? copy, string? problem)
	{
		var playing = copy is { Playing: true };
		Buffer = playing ? $"{copy!.BufferMilliseconds:0}" : "";
		Speed = playing ? $"{copy!.SpeedPartsPerMillion:+0;-0;0}" : "";
		Dropouts = copy is null ? "" : copy.Dropouts.ToString();
		ProblemImage = problem is null ? MessageBoxImage.None : copy is { IsWaiting: true } ? MessageBoxImage.Warning : MessageBoxImage.Error;
		Problem = problem ?? "";
	}

	/// <summary>Shows how long after the picture the device or listener is heard, in milliseconds; null while that is not known.</summary>
	/// <param name="needsLag">Not known because it has no lag: that is for the user to change.</param>
	internal void ShowSync(int? milliseconds, bool needsLag = false)
	{
		Sync = milliseconds is { } sync ? $"{sync:+0;-0;0}" : "";
		InSync = milliseconds is { } value ? !LagAlignment.IsNoticeable(value) : needsLag ? false : null;
	}

	/// <summary>Shows the device’s microphones as Windows has them: enabled while any of them is.</summary>
	internal void ShowMicrophones(IReadOnlyList<RecordingDevice> microphones)
	{
		MicrophoneIds = microphones.Select(m => m.Id).ToList();
		MicrophoneNames = string.Join(", ", microphones.Select(m => m.Name));
		HasMicrophone = microphones.Count > 0;
		MicrophoneOn = microphones.Any(m => m.IsEnabled);
	}

	/// <returns>True when the value changed.</returns>
	private bool Set<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
	{
		if (EqualityComparer<T>.Default.Equals(field, value))
			return false;
		field = value;
		PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
		return true;
	}
}
