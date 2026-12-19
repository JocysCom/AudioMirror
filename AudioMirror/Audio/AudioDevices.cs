using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using static JocysCom.AudioMirror.Audio.CoreAudio;

namespace JocysCom.AudioMirror.Audio;

/// <summary>A playback device as Windows lists it: equal to itself as listed before, until something about it changes.</summary>
internal sealed record PlaybackDevice
{
	public PlaybackDevice(string id, string name, bool isDefault, Guid? containerId)
		=> (Id, Name, IsDefault, ContainerId) = (id, name, isDefault, containerId);

	public string Id { get; }

	public string Name { get; }

	/// <summary>The Windows default playback device, which players use unless told otherwise.</summary>
	public bool IsDefault { get; }

	/// <summary>The hardware the device is part of, which its microphone shares; null when Windows gives none.</summary>
	public Guid? ContainerId { get; }
}

/// <summary>
/// A recording device, such as a headset’s microphone, as Windows lists it: equal to itself as listed before, until something about
/// it changes.
/// </summary>
internal sealed record RecordingDevice
{
	public RecordingDevice(string id, string name, Guid? containerId, bool isEnabled, bool isMicrophone = true)
		=> (Id, Name, ContainerId, IsEnabled, IsMicrophone) = (id, name, containerId, isEnabled, isMicrophone);

	public string Id { get; }

	public string Name { get; }

	/// <summary>The hardware the device is part of; null when Windows gives none.</summary>
	public Guid? ContainerId { get; }

	/// <summary>False when the user disabled it, as on the Recording tab of Windows’ Sound settings.</summary>
	public bool IsEnabled { get; }

	/// <summary>A microphone, which hears sound through the air, and not, say, Stereo Mix, which records what a device plays.</summary>
	public bool IsMicrophone { get; }

	/// <summary>The name, and whether it is disabled, as a screen reader says it: “Microphone (AK5371) • Disabled”.</summary>
	public override string ToString() => IsEnabled ? Name : $"{Name} • Disabled";
}

/// <summary>The default devices Windows keeps: its Sound settings name the two for calls “default communication device”.</summary>
public enum DefaultKind
{
	Playback,
	PlaybackCommunication,
	Recording,
	RecordingCommunication,
}

/// <summary>
/// Finds playback and recording devices, sets the Windows defaults, reads and sets volumes, effects and microphones, and opens
/// audio clients.
/// </summary>
internal static class AudioDevices
{
	/// <summary>Lists the playback devices that are connected and enabled.</summary>
	public static List<PlaybackDevice> GetPlaybackDevices()
	{
		var enumerator = CreateEnumerator();
		var defaultId = GetDefaultId(enumerator, DefaultKind.Playback);
		return Enumerate(enumerator, EDataFlow.eRender, DEVICE_STATE_ACTIVE)
			.Select(d => new PlaybackDevice(d.Id, d.Name, d.Id == defaultId, d.ContainerId))
			.ToList();
	}

	/// <summary>Lists the recording devices that are connected, enabled or disabled.</summary>
	public static List<RecordingDevice> GetRecordingDevices()
		=> Enumerate(CreateEnumerator(), EDataFlow.eCapture, DEVICE_STATE_ACTIVE | DEVICE_STATE_DISABLED)
			.Select(d => new RecordingDevice(d.Id, d.Name, d.ContainerId, d.State == DEVICE_STATE_ACTIVE,
				MicrophoneFormFactors.Contains(d.FormFactor)))
			.ToList();

	/// <summary>True for 32-bit floating-point samples, which Windows mixes in and Audio Mirror’s own sounds are written in.</summary>
	public static bool IsFloat(WaveFormatExtensible format)
		=> format.BitsPerSample == 32 && (format.FormatTag == WAVE_FORMAT_IEEE_FLOAT
			|| format.FormatTag == WAVE_FORMAT_EXTENSIBLE && format.SubFormat == KSDATAFORMAT_SUBTYPE_IEEE_FLOAT);

	/// <summary>
	/// The recording devices that are part of the playback device’s hardware, such as a headset’s microphone. The devices built
	/// into the computer share one container, with its own microphones and Stereo Mix in it, so they get none.
	/// </summary>
	public static List<RecordingDevice> GetOwnMicrophones(PlaybackDevice device, IEnumerable<RecordingDevice> recordings)
		=> device.ContainerId is { } container && container != ComputerContainerId
			? recordings.Where(r => r.ContainerId == container).ToList()
			: new List<RecordingDevice>();

	/// <summary>
	/// False when Windows’ privacy settings keep desktop programs, Audio Mirror among them, from using microphones: one of
	/// “Microphone access” for the whole computer, “Let apps access your microphone” and “Let desktop apps access your microphone”
	/// is off. Windows then refuses every recording stream with “access denied”.
	/// </summary>
	public static bool DesktopAppsMayRecord()
	{
		const string consent = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";
		return IsAllowed(Registry.LocalMachine, consent) && IsAllowed(Registry.CurrentUser, consent)
			&& IsAllowed(Registry.CurrentUser, consent + @"\NonPackaged");
	}

	/// <summary>Enables or disables a device, as Enable and Disable on the Playback and Recording tabs of the Sound settings do.</summary>
	public static void SetEnabled(string id, bool enabled)
		=> CreatePolicyConfig().SetEndpointVisibility(id, enabled);

	/// <summary>
	/// Whether the device’s audio enhancements are on: “Device Default Effects” in Windows’ sound settings, the sound
	/// processing its driver adds. They are on until the user turns them off.
	/// </summary>
	public static bool GetEffects(string id)
	{
		var key = PKEY_AudioEndpoint_Disable_SysFx;
		CreatePolicyConfig().GetPropertyValue(id, true, ref key, out var value);
		try
		{
			return !(value.ValueType == VT_UI4 && unchecked((uint)value.Pointer.ToInt64()) == ENDPOINT_SYSFX_DISABLED);
		}
		finally
		{
			PropVariantClear(ref value);
		}
	}

	/// <summary>Turns the device’s audio enhancements on or off, as Windows’ sound settings do.</summary>
	public static void SetEffects(string id, bool on)
	{
		var key = PKEY_AudioEndpoint_Disable_SysFx;
		var value = new PropVariant { ValueType = VT_UI4, Pointer = new IntPtr(on ? ENDPOINT_SYSFX_ENABLED : ENDPOINT_SYSFX_DISABLED) };
		CreatePolicyConfig().SetPropertyValue(id, true, ref key, ref value);
	}

	/// <summary>The ID of the Windows default device of this kind, or null when there is none.</summary>
	public static string? GetDefaultId(DefaultKind kind)
		=> GetDefaultId(CreateEnumerator(), kind);

	/// <summary>
	/// Makes the device the Windows default of this kind, as “Set as default device” and “Set as default communication device”
	/// in the Sound settings do. It also moves the device to the front of the ones Windows chooses from when the default is
	/// unplugged or another device is plugged in, even when it is the default already.
	/// </summary>
	public static void SetDefault(DefaultKind kind, string id)
	{
		var config = CreatePolicyConfig();
		if (kind is DefaultKind.PlaybackCommunication or DefaultKind.RecordingCommunication)
		{
			config.SetDefaultEndpoint(id, ERole.eCommunications);
			return;
		}
		// Sound for programs and system sounds, and media: the Sound settings set the two together.
		config.SetDefaultEndpoint(id, ERole.eConsole);
		config.SetDefaultEndpoint(id, ERole.eMultimedia);
	}

	/// <summary>The IDs of the devices, for playback and for recording, that are connected and enabled.</summary>
	public static HashSet<string> GetConnectedIds()
		=> new(Enumerate(CreateEnumerator(), EDataFlow.eAll, DEVICE_STATE_ACTIVE).Select(d => d.Id));

	/// <summary>Whether the device is connected and enabled, which a default device has to be.</summary>
	public static bool IsConnected(string id)
	{
		try
		{
			GetDevice(id).GetState(out var state);
			return state == DEVICE_STATE_ACTIVE;
		}
		catch (Exception ex) when (IsDeviceError(ex))
		{
			// Removed from Windows since.
			return false;
		}
	}

	/// <summary>The device’s name as Windows shows it.</summary>
	public static string GetName(string id) => ReadProperties(GetDevice(id)).Name;

	/// <summary>The device’s volume in Windows, from 0 to 1, and whether it is muted.</summary>
	public static (float Level, bool Muted) GetVolume(string id)
	{
		var volume = Activate<IAudioEndpointVolume>(GetDevice(id));
		try
		{
			volume.GetMasterVolumeLevelScalar(out var level);
			volume.GetMute(out var muted);
			return (level, muted);
		}
		finally
		{
			Release(volume);
		}
	}

	/// <summary>
	/// How loud the device’s volume leaves the sound that a loopback recording of it gets, from 0 to 1. A device with a volume
	/// control of its own gets the sound as it is, and so does the recording; for any other, Windows changes the sound first.
	/// Whether the device is muted is not counted.
	/// </summary>
	public static double GetLoopbackVolume(IAudioEndpointVolume volume)
	{
		volume.QueryHardwareSupport(out var hardware);
		if ((hardware & ENDPOINT_HARDWARE_SUPPORT_VOLUME) != 0)
			return 1;
		volume.GetMasterVolumeLevel(out var decibels);
		return Math.Pow(10, decibels / 20);
	}

	/// <summary>
	/// Gives the device a volume in Windows, from 0 to 1, and a mute state, sending only what differs from what it has: a device
	/// with a volume control of its own, such as a Bluetooth transmitter, passes every change on to the headphones.
	/// </summary>
	public static void SetVolume(string id, float level, bool muted)
	{
		var volume = Activate<IAudioEndpointVolume>(GetDevice(id));
		try
		{
			var context = Guid.Empty;
			volume.GetMasterVolumeLevelScalar(out var currentLevel);
			if (currentLevel != level)
				volume.SetMasterVolumeLevelScalar(level, ref context);
			volume.GetMute(out var currentMuted);
			if (currentMuted != muted)
				volume.SetMute(muted, ref context);
		}
		finally
		{
			Release(volume);
		}
	}

	/// <summary>Gets a device by its ID, which stays the same while the device is unplugged and plugged in again.</summary>
	public static IMMDevice GetDevice(string id)
	{
		CreateEnumerator().GetDevice(id, out var device);
		return device;
	}

	/// <summary>Activates one of the device’s interfaces, such as its audio client or its volume control.</summary>
	public static T Activate<T>(IMMDevice device)
	{
		var iid = typeof(T).GUID;
		device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var instance);
		return (T)instance;
	}

	/// <summary>Gets one of a stream’s services, such as its render client or its clock.</summary>
	public static T GetService<T>(IAudioClient client)
	{
		var iid = typeof(T).GUID;
		client.GetService(ref iid, out var service);
		return (T)service;
	}

	/// <summary>
	/// Releases an audio client, one of its services, or a volume control now, instead of when the garbage collector runs:
	/// a stream closes only once its client and every service got from it are released. Nothing else holds these objects.
	/// </summary>
	public static void Release(object? comObject)
	{
		if (comObject is not null && Marshal.IsComObject(comObject))
			Marshal.FinalReleaseComObject(comObject);
	}

	/// <summary>
	/// True for the exceptions Core Audio’s errors become when a device is unplugged, disabled or refuses a stream: .NET turns
	/// their error codes into these types. For a device just removed, Windows can say that a file is not found.
	/// </summary>
	public static bool IsDeviceError(Exception ex)
		=> ex is ExternalException
		|| ex is InvalidCastException
		|| ex is ArgumentException
		|| ex is UnauthorizedAccessException
		|| ex is NotImplementedException
		|| ex is IOException;

	/// <summary>
	/// Why a device does not play or record, with what the user can do about it. It goes by the error’s code: opening a stream
	/// leaves the text “Not implemented” behind on its thread, though it works, and .NET gives that text to the next error there.
	/// </summary>
	public static string Explain(Exception ex) => ex.HResult switch
	{
		AUDCLNT_E_DEVICE_INVALIDATED or AUDCLNT_E_ENDPOINT_CREATE_FAILED => "Windows cannot use it now. If this lasts, reconnect it. "
			+ "Two audio adapters in one USB hub can cause this: plug one into another hub or straight into the PC.",
		AUDCLNT_E_DEVICE_IN_USE => "Another program has it to itself, in exclusive mode: close that program.",
		_ when IsDeviceError(ex) => (Marshal.GetExceptionForHR(ex.HResult, new IntPtr(-1)) ?? ex).Message,
		_ => ex.Message,
	};

	/// <summary>
	/// The name without the padding some USB devices report in theirs, which Windows keeps. The AK5371 microphone chip pads its
	/// name with spaces to 25 characters, so Windows names it “Microphone (AK5371”, 19 spaces and “)”: this gives
	/// “Microphone (AK5371)”.
	/// </summary>
	internal static string TidyName(string name)
		=> Regex.Replace(name.Trim(), @"\s+", " ").Replace("( ", "(").Replace(" )", ")");

	/// <summary>Where Windows keeps its Bluetooth audio remote control setting.</summary>
	private const string BluetoothRemoteControlKey = @"SYSTEM\CurrentControlSet\Control\Bluetooth\Audio\AVRCP\CT";

	/// <summary>
	/// Windows does not send volume changes to Bluetooth headphones (“absolute volume”), but changes the sound’s own volume, as
	/// some earbuds fail on those commands: one goes silent at the next change. Reading needs no administrator.
	/// </summary>
	public static bool AbsoluteVolumeOff
	{
		get
		{
			using var key = Registry.LocalMachine.OpenSubKey(BluetoothRemoteControlKey);
			return key?.GetValue("DisableAbsoluteVolume") is int value && value == 1;
		}
	}

	/// <summary>Turns Bluetooth absolute volume off or on, from Windows’ next start. Needs an administrator.</summary>
	/// <exception cref="UnauthorizedAccessException">Not an administrator.</exception>
	public static void SetAbsoluteVolumeOff(bool off)
	{
		using var key = Registry.LocalMachine.CreateSubKey(BluetoothRemoteControlKey);
		key.SetValue("DisableAbsoluteVolume", off ? 1 : 0, RegistryValueKind.DWord);
	}

	/// <summary>True unless the privacy setting’s key says "Deny": without the key, Windows allows.</summary>
	private static bool IsAllowed(RegistryKey root, string path)
	{
		using var key = root.OpenSubKey(path);
		return !string.Equals(key?.GetValue("Value") as string, "Deny", StringComparison.OrdinalIgnoreCase);
	}

	private static IMMDeviceEnumerator CreateEnumerator()
		=> (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();

	private static IPolicyConfig CreatePolicyConfig()
		=> (IPolicyConfig)new PolicyConfigClientComObject();

	private static IEnumerable<(string Id, uint State, string Name, Guid? ContainerId, uint FormFactor)> Enumerate(
		IMMDeviceEnumerator enumerator, EDataFlow flow, uint states)
	{
		enumerator.EnumAudioEndpoints(flow, states, out var collection);
		collection.GetCount(out var count);
		for (uint i = 0; i < count; i++)
		{
			collection.Item(i, out var device);
			device.GetId(out var id);
			device.GetState(out var state);
			var (name, containerId, formFactor) = ReadProperties(device);
			yield return (id, state, name, containerId, formFactor);
		}
	}

	private static string? GetDefaultId(IMMDeviceEnumerator enumerator, DefaultKind kind)
	{
		var flow = kind is DefaultKind.Playback or DefaultKind.PlaybackCommunication ? EDataFlow.eRender : EDataFlow.eCapture;
		var role = kind is DefaultKind.Playback or DefaultKind.Recording ? ERole.eMultimedia : ERole.eCommunications;
		try
		{
			enumerator.GetDefaultAudioEndpoint(flow, role, out var device);
			device.GetId(out var id);
			return id;
		}
		catch (COMException)
		{
			// Windows has no default device when none is connected.
			return null;
		}
	}

	/// <summary>The device’s name as Windows shows it, the hardware it is part of, and what kind of device it is.</summary>
	private static (string Name, Guid? ContainerId, uint FormFactor) ReadProperties(IMMDevice device)
	{
		device.OpenPropertyStore(STGM_READ, out var store);
		var (nameKey, containerKey, formFactorKey) = (PKEY_Device_FriendlyName, PKEY_Device_ContainerId, PKEY_AudioEndpoint_FormFactor);
		PropVariant name = default, container = default, formFactor = default;
		try
		{
			// Each value read is cleared, even when reading the next one fails.
			store.GetValue(ref nameKey, out name);
			store.GetValue(ref containerKey, out container);
			store.GetValue(ref formFactorKey, out formFactor);
			return (TidyName(Marshal.PtrToStringUni(name.Pointer) ?? ""),
				container.ValueType == VT_CLSID ? Marshal.PtrToStructure<Guid>(container.Pointer) : null,
				formFactor.ValueType == VT_UI4 ? unchecked((uint)formFactor.Pointer.ToInt64()) : uint.MaxValue);
		}
		finally
		{
			PropVariantClear(ref name);
			PropVariantClear(ref container);
			PropVariantClear(ref formFactor);
		}
	}
}
