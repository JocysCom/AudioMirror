using System.Runtime.InteropServices;

namespace JocysCom.AudioMirror.Audio;

/// <summary>
/// Windows Core Audio (WASAPI) declarations: device enumeration, audio clients, loopback capture, playback-rate adjustment and
/// device volume.
/// </summary>
internal static class CoreAudio
{
	#region Constants

	public const uint CLSCTX_ALL = 0x17;

	/// <summary>Core Audio gives every time, period and buffer length in units of 100 nanoseconds: so many to a second, and a millisecond.</summary>
	public const long REFTIMES_PER_SEC = 10_000_000;
	public const long REFTIMES_PER_MILLISEC = 10_000;

	public const uint DEVICE_STATE_ACTIVE = 0x1;
	/// <summary>Disabled by the user, as on the Playback and Recording tabs of Windows’ Sound settings.</summary>
	public const uint DEVICE_STATE_DISABLED = 0x2;
	public const uint STGM_READ = 0x0;

	public const ushort VT_UI4 = 19;
	public const ushort VT_CLSID = 72;

	/// <summary><see cref="PKEY_AudioEndpoint_Disable_SysFx"/> values: the device’s audio enhancements are on, or off.</summary>
	public const uint ENDPOINT_SYSFX_ENABLED = 0;
	public const uint ENDPOINT_SYSFX_DISABLED = 1;

	public const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
	public const uint AUDCLNT_STREAMFLAGS_EVENTCALLBACK = 0x00040000;
	public const uint AUDCLNT_STREAMFLAGS_NOPERSIST = 0x00080000;
	/// <summary>Lets the client change the stream’s sample rate while it plays, through <see cref="IAudioClockAdjustment"/>.</summary>
	public const uint AUDCLNT_STREAMFLAGS_RATEADJUST = 0x00100000;
	public const uint AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY = 0x08000000;
	/// <summary>Windows converts the client’s format to the device’s mix format (channels and sample rate).</summary>
	public const uint AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM = 0x80000000;

	public const uint AUDCLNT_BUFFERFLAGS_SILENT = 0x2;
	/// <summary>The recorded packet’s time is not valid.</summary>
	public const uint AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR = 0x4;

	/// <summary>The device has a volume control of its own: Windows leaves the sound as it is.</summary>
	public const uint ENDPOINT_HARDWARE_SUPPORT_VOLUME = 0x1;

	/// <summary>Success code: the capture buffer has no packet to read yet.</summary>
	public const int AUDCLNT_S_BUFFER_EMPTY = 0x08890001;

	/// <summary>The device is gone, was just changed, or does not answer, so Windows cannot open it.</summary>
	public const int AUDCLNT_E_DEVICE_INVALIDATED = unchecked((int)0x88890004);

	/// <summary>Another program has the device to itself, in exclusive mode.</summary>
	public const int AUDCLNT_E_DEVICE_IN_USE = unchecked((int)0x8889000A);

	/// <summary>Windows did not get the device ready, for the same reasons as <see cref="AUDCLNT_E_DEVICE_INVALIDATED"/>.</summary>
	public const int AUDCLNT_E_ENDPOINT_CREATE_FAILED = unchecked((int)0x8889000F);

	public const ushort WAVE_FORMAT_IEEE_FLOAT = 0x0003;
	public const ushort WAVE_FORMAT_EXTENSIBLE = 0xFFFE;
	public static readonly Guid KSDATAFORMAT_SUBTYPE_IEEE_FLOAT = new("00000003-0000-0010-8000-00aa00389b71");

	/// <summary>PKEY_Device_FriendlyName: the device name Windows shows, such as “Speakers (Realtek(R) Audio)”.</summary>
	public static readonly PropertyKey PKEY_Device_FriendlyName = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 14);

	/// <summary>
	/// PKEY_Device_ContainerId: the same for every device of one piece of hardware, such as a headset’s earphones and
	/// microphone. Devices built into the computer share <see cref="ComputerContainerId"/>.
	/// </summary>
	public static readonly PropertyKey PKEY_Device_ContainerId = new(new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), 2);

	/// <summary>The container of the devices built into the computer itself.</summary>
	public static readonly Guid ComputerContainerId = new("00000000-0000-0000-ffff-ffffffffffff");

	/// <summary>PKEY_AudioEndpoint_FormFactor: what kind of device it is, one of the EndpointFormFactor values, such as Microphone.</summary>
	public static readonly PropertyKey PKEY_AudioEndpoint_FormFactor = new(new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), 0);

	/// <summary>EndpointFormFactor values of the recording devices that hear sound through the air.</summary>
	public static readonly uint[] MicrophoneFormFactors = { 4, 5, 6 }; // Microphone, Headset, Handset

	/// <summary>
	/// PKEY_AudioEndpoint_Disable_SysFx: whether the device’s audio enhancements, “Device Default Effects” in Windows’ sound
	/// settings, are off. It is kept with the device’s effects settings, which <see cref="IPolicyConfig"/> reads and writes;
	/// the device’s own property store does not have it.
	/// </summary>
	public static readonly PropertyKey PKEY_AudioEndpoint_Disable_SysFx = new(new Guid("1da5d803-d492-4edd-8c23-e0c0ffee7f0e"), 5);

	#endregion

	#region Enumerations and structures

	public enum EDataFlow { eRender = 0, eCapture = 1, eAll = 2 }

	public enum ERole { eConsole = 0, eMultimedia = 1, eCommunications = 2 }

	public enum AudioClientShareMode { Shared = 0, Exclusive = 1 }

	[StructLayout(LayoutKind.Sequential)]
	public struct PropertyKey
	{
		public Guid FormatId;
		public int PropertyId;
		public PropertyKey(Guid formatId, int propertyId)
		{
			FormatId = formatId;
			PropertyId = propertyId;
		}
	}

	/// <summary>PROPVARIANT: <see cref="Pointer"/> holds a string’s or a GUID’s address, or a 32-bit number in its low bytes.</summary>
	[StructLayout(LayoutKind.Sequential)]
	public struct PropVariant
	{
		public ushort ValueType;
		public ushort Reserved1;
		public ushort Reserved2;
		public ushort Reserved3;
		public IntPtr Pointer;
		public IntPtr Pointer2;
	}

	/// <summary>WAVEFORMATEXTENSIBLE: a 40-byte format description; the first 18 bytes are WAVEFORMATEX.</summary>
	[StructLayout(LayoutKind.Sequential, Pack = 2)]
	public struct WaveFormatExtensible
	{
		public ushort FormatTag;
		public ushort Channels;
		public uint SamplesPerSec;
		public uint AvgBytesPerSec;
		public ushort BlockAlign;
		public ushort BitsPerSample;
		public ushort ExtraSize;
		public ushort ValidBitsPerSample;
		public uint ChannelMask;
		public Guid SubFormat;
	}

	#endregion

	#region Interfaces

	[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	public interface IMMDeviceEnumerator
	{
		void EnumAudioEndpoints(EDataFlow dataFlow, uint stateMask, out IMMDeviceCollection devices);
		void GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice endpoint);
		void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
	}

	[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	public interface IMMDeviceCollection
	{
		void GetCount(out uint count);
		void Item(uint index, out IMMDevice device);
	}

	[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	public interface IMMDevice
	{
		void Activate(ref Guid iid, uint clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
		void OpenPropertyStore(uint access, out IPropertyStore properties);
		void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
		void GetState(out uint state);
	}

	[ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	public interface IPropertyStore
	{
		void GetCount(out uint count);
		void GetAt(uint index, out PropertyKey key);
		void GetValue(ref PropertyKey key, out PropVariant value);
	}

	[ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	public interface IAudioClient
	{
		[PreserveSig]
		int Initialize(AudioClientShareMode shareMode, uint streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);
		void GetBufferSize(out uint bufferFrames);
		void GetStreamLatency(out long latency);
		void GetCurrentPadding(out uint paddingFrames);
		[PreserveSig]
		int IsFormatSupported(AudioClientShareMode shareMode, IntPtr format, out IntPtr closestMatch);
		void GetMixFormat(out IntPtr deviceFormat);
		void GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
		void Start();
		void Stop();
		void Reset();
		void SetEventHandle(IntPtr eventHandle);
		void GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
	}

	[ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	public interface IAudioRenderClient
	{
		void GetBuffer(uint framesRequested, out IntPtr data);
		void ReleaseBuffer(uint framesWritten, uint flags);
	}

	[ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	public interface IAudioCaptureClient
	{
		[PreserveSig]
		int GetBuffer(out IntPtr data, out uint framesToRead, out uint flags, out ulong devicePosition, out ulong qpcPosition);
		void ReleaseBuffer(uint framesRead);
		void GetNextPacketSize(out uint framesInNextPacket);
	}

	[ComImport, Guid("F6E4C0A0-46D9-4FB8-BE21-57A3EF2B626C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	public interface IAudioClockAdjustment
	{
		void SetSampleRate(float sampleRate);
	}

	/// <summary>
	/// The stream’s play position by the device’s clock, interpolated between the engine’s steps. It counts at the stream’s
	/// normal rate even while <see cref="IAudioClockAdjustment"/> speeds the stream up or slows it down.
	/// </summary>
	[ComImport, Guid("CD63314F-3FBA-4a1b-812C-EF96358728E7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	public interface IAudioClock
	{
		void GetFrequency(out ulong frequency);
		void GetPosition(out ulong position, out ulong qpcPosition);
	}

	/// <summary>
	/// A device’s volume and mute as Windows shows them, the same for every program. Only the methods up to
	/// <see cref="QueryHardwareSupport"/> are declared: the one after it is not called, nor are the three before it, which only
	/// hold their places.
	/// </summary>
	[ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	public interface IAudioEndpointVolume
	{
		void RegisterControlChangeNotify(IntPtr notify);
		void UnregisterControlChangeNotify(IntPtr notify);
		void GetChannelCount(out uint channelCount);
		void SetMasterVolumeLevel(float levelDecibels, ref Guid eventContext);
		void SetMasterVolumeLevelScalar(float level, ref Guid eventContext);
		void GetMasterVolumeLevel(out float levelDecibels);
		void GetMasterVolumeLevelScalar(out float level);
		void SetChannelVolumeLevel(uint channel, float levelDecibels, ref Guid eventContext);
		void SetChannelVolumeLevelScalar(uint channel, float level, ref Guid eventContext);
		void GetChannelVolumeLevel(uint channel, out float levelDecibels);
		void GetChannelVolumeLevelScalar(uint channel, out float level);
		void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);
		void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
		void GetVolumeStepInfo();
		void VolumeStepUp();
		void VolumeStepDown();
		void QueryHardwareSupport(out uint hardwareSupport);
	}

	[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
	public class MMDeviceEnumeratorComObject
	{
	}

	/// <summary>
	/// The interface Windows’ own Sound settings use to choose the default device, to enable and disable devices and to change
	/// their effects settings. Microsoft does not document it, but it has stayed the same from Windows 7 to Windows 11, and many
	/// audio tools use it; it needs no administrator rights. The first eight methods are not called: they only hold their
	/// places in the interface. The property methods’ layout, with the store flag, was checked on Windows 11 by reading a
	/// device’s name through them.
	/// </summary>
	[ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	public interface IPolicyConfig
	{
		void GetMixFormat();
		void GetDeviceFormat();
		void ResetDeviceFormat();
		void SetDeviceFormat();
		void GetProcessingPeriod();
		void SetProcessingPeriod();
		void GetShareMode();
		void SetShareMode();
		/// <param name="fxStore">True for the device’s effects settings, false for its other properties.</param>
		void GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId, [MarshalAs(UnmanagedType.Bool)] bool fxStore,
			ref PropertyKey key, out PropVariant value);
		/// <param name="fxStore">True for the device’s effects settings, false for its other properties.</param>
		void SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId, [MarshalAs(UnmanagedType.Bool)] bool fxStore,
			ref PropertyKey key, ref PropVariant value);
		void SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, ERole role);
		/// <summary>Enables or disables the device, as Enable and Disable in the Sound settings’ device lists do.</summary>
		void SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string deviceId, [MarshalAs(UnmanagedType.Bool)] bool visible);
	}

	[ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
	public class PolicyConfigClientComObject
	{
	}

	#endregion

	#region Native functions

	[DllImport("ole32.dll")]
	public static extern int PropVariantClear(ref PropVariant value);

	/// <summary>Gives the calling thread the Windows "Pro Audio" scheduling class, so audio threads run on time under load.</summary>
	[DllImport("avrt.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	public static extern IntPtr AvSetMmThreadCharacteristics(string taskName, ref uint taskIndex);

	[DllImport("avrt.dll", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	public static extern bool AvRevertMmThreadCharacteristics(IntPtr avrtHandle);

	#endregion
}
