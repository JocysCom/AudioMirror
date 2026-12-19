using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Xml.Serialization;
using JocysCom.AudioMirror.Audio;
using JocysCom.ClassLibrary.Controls;
using JocysCom.ClassLibrary.Controls.Themes;

namespace JocysCom.AudioMirror;

/// <summary>The settings Audio Mirror keeps between runs, in an XML file in the user’s application data folder.</summary>
public sealed class AppSettings : ITrayManagerSettings
{
	private static readonly XmlSerializer Serializer = new(typeof(AppSettings));

	private bool _startWithWindows;

	/// <summary>Tells the tray manager when <see cref="StartWithWindows"/> changes, so it adds or removes the Windows start-up entry.</summary>
	public event PropertyChangedEventHandler? PropertyChanged;

	/// <summary>Open Audio Mirror, in the notification area, when the user signs in to Windows.</summary>
	public bool StartWithWindows
	{
		get => _startWithWindows;
		set
		{
			if (_startWithWindows == value)
				return;
			_startWithWindows = value;
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StartWithWindows)));
		}
	}

	// Fixed choices, not settings, so the file does not store them: started with Windows, the window waits in the notification
	// area; minimized, it goes there too; closed, Audio Mirror stops.
	WindowState ITrayManagerSettings.StartWithWindowsState => WindowState.Minimized;
	bool ITrayManagerSettings.MinimizeToTray => true;
	bool ITrayManagerSettings.MinimizeOnClose => false;

	/// <summary>
	/// Every playback device that Audio Mirror has listed and every network device that may listen, kept while it is not connected. In
	/// the file they still have the names they started with.
	/// </summary>
	[XmlArray("Targets"), XmlArrayItem("TargetSetting")]
	public List<DeviceSetting> Devices { get; set; } = new();

	/// <summary>
	/// The audio delay for video players, in milliseconds, that everything is lined up with: below 0, as it plays the sound earlier.
	/// It stays when devices come and go, so that those in sync, and the players, need no change. Null until it is first needed.
	/// </summary>
	public int? PlayerDelay { get; set; }

	/// <summary>
	/// <see cref="PlayerDelay"/> is the user’s own: CONFIGURE sets it in the players as it is, whatever it leaves out of sync. With a
	/// long one, slower devices can join and no player has to be closed for them. Otherwise it goes with the largest lag.
	/// </summary>
	public bool PlayerDelayFixed { get; set; }

	/// <summary>Audio Mirror does by itself what CONFIGURE does, once a device that gets a lag or connects is out of sync.</summary>
	public bool AutoConfigure { get; set; }

	/// <summary>The theme chosen on the Options tab: by default Auto, shown as System, which follows Windows’ setting for apps.</summary>
	public ThemeType Theme { get; set; }

	/// <summary>The font of the windows’ text, chosen there too, by its family’s name; null for Windows’ own.</summary>
	public string? InterfaceFont { get; set; }

	/// <summary>The size of the windows’ text in points, chosen there too; null for Windows’ own.</summary>
	public double? InterfaceFontSize { get; set; }

	/// <summary>How many chirps a lag measurement plays, as set in the lag window.</summary>
	public int ChirpCount { get; set; } = LagMeter.DefaultChirps;

	/// <summary>The Log tab notes what happens: not until the user asks for it. A crash saves the log and the error.</summary>
	public bool KeepLog { get; set; }

	/// <summary>The log’s lines are also saved, in one file a day.</summary>
	public bool SaveLog { get; set; }

	/// <summary>The folder the user chose for the log’s files; null for the default one.</summary>
	public string? LogFolder { get; set; }

	/// <summary>The name of the last crash’s file that the Log tab has shown, as it shows each only once.</summary>
	public string? CrashShown { get; set; }

	/// <summary>
	/// A microphone Audio Mirror switched on to measure a lag and has not switched off again. It is saved before the microphone
	/// is switched on, so that if Audio Mirror ends first, as in a crash, its next start switches the microphone off.
	/// </summary>
	public string? MicrophoneSwitchedOn { get; set; }

	/// <summary>
	/// The microphones whose effects Audio Mirror changed to measure a lag and has not given back yet. They are saved before the
	/// change, so that if Audio Mirror ends first, as in a crash, its next start gives the effects back.
	/// </summary>
	public List<MicrophoneEffects> MicrophoneEffects { get; set; } = new();

	/// <summary>
	/// When Audio Mirror closes, Windows gets back the default playback device it had, and the next start makes the source the
	/// default again. Off, the source stays the default, and the next start uses the default Windows has.
	/// </summary>
	public bool RestorePlayback { get; set; } = true;

	/// <summary>The same for the default communication devices: the one that plays, and the microphone, which no start changes.</summary>
	public bool RestoreCommunication { get; set; } = true;

	/// <summary>When Audio Mirror closes, Windows gets back the default recording device it had.</summary>
	public bool RestoreRecording { get; set; } = true;

	/// <summary>What <see cref="DefaultDevices"/> keeps: Windows’ default devices without Audio Mirror, and while it runs.</summary>
	public List<DefaultDevice> Defaults { get; set; } = new();

	/// <summary>
	/// Listening in browsers over the local network. Each listener’s own settings are kept in <see cref="Devices"/>, as a
	/// device’s.
	/// </summary>
	public ListenerSettings Listeners { get; set; } = new();

	/// <summary>The folder that holds the settings.</summary>
	public static string DefaultFolder { get; } = Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Jocys.com", "Audio Mirror");

	public static string DefaultPath { get; } = Path.Combine(DefaultFolder, "Settings.xml");

	/// <summary>
	/// Reads the settings, or returns the defaults when the file is missing or damaged. A damaged file is kept beside it, with
	/// “.damaged” added to its name, as the defaults are saved over it. A file that cannot be opened, such as one locked by
	/// another program, throws instead: the defaults would be saved over the user’s settings.
	/// </summary>
	public static AppSettings Load(string path)
	{
		if (!File.Exists(path))
			return new AppSettings();
		try
		{
			using var stream = File.OpenRead(path);
			return (AppSettings)Serializer.Deserialize(stream);
		}
		catch (InvalidOperationException)
		{
			// The file is damaged or from an incompatible version: start with the defaults rather than not at all.
			File.Copy(path, path + ".damaged", overwrite: true);
			return new AppSettings();
		}
	}

	public void Save(string path)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		SafeFile.Write(path, stream => Serializer.Serialize(stream, this));
	}

	/// <summary>Saves the settings to <see cref="DefaultPath"/>.</summary>
	/// <returns>Null once saved; otherwise why the file could not be written.</returns>
	public string? TrySave()
	{
		try
		{
			Save(DefaultPath);
			return null;
		}
		// The XML writer wraps a write error, such as a full disk, in an InvalidOperationException.
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException)
		{
			return (ex.InnerException ?? ex).Message;
		}
	}

	/// <summary>Returns the device’s setting, or null when it has none.</summary>
	public DeviceSetting? FindDevice(string deviceId) => Devices.FirstOrDefault(d => d.DeviceId == deviceId);

	/// <summary>Returns the device’s setting, adding a new one when the device has none yet.</summary>
	public DeviceSetting GetDevice(string deviceId)
	{
		var device = FindDevice(deviceId);
		if (device is null)
		{
			device = new DeviceSetting { DeviceId = deviceId };
			Devices.Add(device);
		}
		return device;
	}

	/// <summary>Returns what is kept about the default device of this kind, adding it when there is nothing yet.</summary>
	public DefaultDevice GetDefault(DefaultKind kind)
	{
		var device = Defaults.FirstOrDefault(d => d.Kind == kind);
		if (device is null)
		{
			device = new DefaultDevice { Kind = kind };
			Defaults.Add(device);
		}
		return device;
	}

	/// <summary>
	/// Records a new source, chosen in Audio Mirror or in Windows: the old source takes the status the new one had, Enabled or
	/// Disabled, so the two devices swap.
	/// </summary>
	public void ChangeSource(string oldSourceId, string newSourceId)
		=> GetDevice(oldSourceId).Enabled = GetDevice(newSourceId).Enabled;
}

/// <summary>What is kept of one playback or network device, for when it is the source and for when it is a copy or listens.</summary>
public sealed class DeviceSetting
{
	public string DeviceId { get; set; } = "";

	/// <summary>The device’s name when last seen, so the file is readable.</summary>
	public string Name { get; set; } = "";

	/// <summary>Copy the source’s sound to this device.</summary>
	public bool Enabled { get; set; }

	/// <summary>Nobody hears the device while it is the source, as with a virtual cable: its lag then does not count.</summary>
	public bool Silent { get; set; }

	/// <summary>Extra delay for this copy, to line it up with slower headphones.</summary>
	public int DelayMilliseconds { get; set; }

	/// <summary>The device’s measured lag, kept for when it plays again; null until measured.</summary>
	public int? LagMilliseconds { get; set; }

	/// <summary>The least delay a listener needs to ride out its network’s hiccups, as last found while it listened.</summary>
	public int LeastDelayMilliseconds { get; set; }
}

/// <summary>What a microphone’s effects were before Audio Mirror changed them.</summary>
public sealed class MicrophoneEffects
{
	public string DeviceId { get; set; } = "";

	public bool On { get; set; }
}

/// <summary>One of Windows’ default devices: what it is without Audio Mirror, and what it is while Audio Mirror runs.</summary>
public sealed class DefaultDevice
{
	public DefaultKind Kind { get; set; }

	/// <summary>The devices Windows gets back when Audio Mirror closes: the first one that is connected then.</summary>
	[XmlElement("WindowsId")]
	public List<string> WindowsIds { get; set; } = new();

	/// <summary>
	/// The default while Audio Mirror runs, as it was when it last closed or as chosen since: for playback the source, which each
	/// start makes the default again. Null while Audio Mirror has only ever used the one Windows has.
	/// </summary>
	public string? MirrorId { get; set; }

	/// <summary>
	/// Audio Mirror has changed the default, and Windows has not got its own back yet. Saved before the change, so that even a
	/// crash does not lose it.
	/// </summary>
	public bool Changed { get; set; }
}

/// <summary>A device that may listen.</summary>
public sealed class KnownListener
{
	/// <summary>The listener’s ID, as in <see cref="DeviceSetting.DeviceId"/>.</summary>
	public string Id { get; set; } = "";

	/// <summary>The device’s own public key, in base 64; its private key never leaves the device.</summary>
	public string PublicKey { get; set; } = "";
}

/// <summary>Listening in browsers: the web page that devices on the local network play the source’s sound from.</summary>
public sealed class ListenerSettings
{
	/// <summary>Audio Mirror listens for browsers. Off, nothing listens on the network.</summary>
	public bool Enabled { get; set; }

	/// <summary>The PC’s address that browsers connect to, kept so the QR code stays the same; empty for the best one.</summary>
	public string Address { get; set; } = "";

	/// <summary>The port browsers connect to; the next free one is taken, and kept, when this one is in use.</summary>
	public int Port { get; set; } = 8765;

	/// <summary>Browsers connect over HTTPS, once each device has installed Audio Mirror’s authority.</summary>
	public bool Https { get; set; }

	/// <summary>
	/// The public networks the user allowed listening on, by the ID Windows gives each network. On a public network Audio Mirror
	/// listens only when it is one of these; on a private network, whenever Windows Firewall lets it.
	/// </summary>
	public List<string> AllowedNetworks { get; set; } = new();

	/// <summary>The access key, encrypted for the Windows user.</summary>
	public string AccessKey { get; set; } = "";

	/// <summary>The devices that may listen. The list is replaced, never changed, as connections add to it while it is saved.</summary>
	public List<KnownListener> Known { get; set; } = new();

	/// <summary>The PC’s own private key, encrypted for the Windows user.</summary>
	public string Identity { get; set; } = "";

	/// <summary>The HTTPS authority’s certificate. Its private key stays in Windows’ key store.</summary>
	public string Authority { get; set; } = "";
}
