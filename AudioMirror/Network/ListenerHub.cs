using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using JocysCom.AudioMirror.Audio;
using static JocysCom.AudioMirror.Audio.CoreAudio;

namespace JocysCom.AudioMirror.Network;

/// <summary>
/// Listening in browsers: runs the web server, lets known listeners in, sends each enabled listener the
/// source’s sound as Audio Mirror records it, and tells the window which listeners are connected and how they play. The
/// window decides whether a listener plays and its extra delay, as it does for devices.
/// </summary>
internal sealed class ListenerHub : IDisposable
{
	/// <summary>The start of the names of the HTTPS keys in Windows’ key store.</summary>
	public const string DefaultKeyName = "JocysCom.AudioMirror";

	/// <summary>The ports tried: the saved one, then the ones after it while each is taken.</summary>
	private const int PortsTried = 10;

	/// <summary>How long a new listener has to send its first report before its row says it is not playing.</summary>
	private static readonly TimeSpan ReportGrace = TimeSpan.FromSeconds(3);

	private readonly ListenerSettings _settings;
	private readonly ListenerAccess _access;
	private readonly string _keyName;
	private readonly object _lock = new();
	private readonly List<ListenerSession> _sessions = new();

	/// <summary>Whether each listener plays, and its extra delay, as the window last said; a listener it has not yet seen is silent.</summary>
	private readonly Dictionary<string, (bool Enabled, int Delay)> _choices = new();

	private readonly byte[] _identityPrivate;
	private readonly byte[] _identityPublic;

	/// <summary>The listeners the source’s sound goes to: read on the audio thread, replaced whole when it changes.</summary>
	private volatile ListenerSession[] _listeners = Array.Empty<ListenerSession>();

	/// <summary>The source’s sample rate, which every listener is told: under <see cref="_lock"/>.</summary>
	private int _sampleRate = 48000;

	/// <summary>
	/// How much of each of the source’s channels goes into a listener’s left and right; empty while the source’s format cannot be
	/// sent. On the audio thread only.
	/// </summary>
	private (float Left, float Right)[] _mix = Array.Empty<(float, float)>();

	/// <summary>The place in the sound of the next packet’s first frame, counted from any start: on the audio thread only.</summary>
	private uint _place;

	/// <summary>Recording has just started, so the next packet does not follow the last one: on the audio thread only.</summary>
	private bool _recordingStarted;

	private ListenerServer? _server;

	/// <summary>
	/// Counts the times listening stopped or the key changed: a listener’s handshake that began before either no longer lets it in.
	/// </summary>
	private int _generation;

	/// <param name="settings">The settings; new keys made here go into them, so save them after.</param>
	/// <param name="keyName">The start of the names of the HTTPS keys in Windows’ key store.</param>
	public ListenerHub(ListenerSettings settings, string keyName = DefaultKeyName)
	{
		_settings = settings;
		_keyName = keyName;
		_identityPrivate = ListenerKeys.Unprotect(settings.Identity) ?? ListenerKeys.NewPrivateKey();
		settings.Identity = ListenerKeys.Protect(_identityPrivate);
		_identityPublic = Nacl.ScalarMultBase(_identityPrivate);
		_access = new ListenerAccess(settings);
	}

	/// <summary>
	/// A device became known, and may listen from now on: save the settings, and show the next one-time code. Raised on its
	/// connection’s thread.
	/// </summary>
	public event EventHandler<ListenerSession>? Paired;

	/// <summary>A listener was let in. Raised on its connection’s thread.</summary>
	public event EventHandler<ListenerSession>? Joined;

	/// <summary>A listener’s connection ended. Raised on its connection’s thread.</summary>
	public event EventHandler<ListenerSession>? Left;

	/// <summary>Too many wrong keys were typed: the PC checks none for a while. Raised on a connection’s thread.</summary>
	public event EventHandler? KeysPaused
	{
		add => _access.KeysPaused += value;
		remove => _access.KeysPaused -= value;
	}

	public bool IsRunning => _server is not null;

	/// <summary>Why listeners cannot connect, in words for the user; null while they can.</summary>
	public string? Problem { get; private set; }

	/// <summary>The address listeners connect to; null while not listening.</summary>
	public IPAddress? Address { get; private set; }

	public int Port => _settings.Port;

	public bool Https => _settings.Https;

	/// <summary>The key that makes a device known when it is typed there, as the user reads it.</summary>
	public string AccessKey => _access.Key;

	/// <summary>The fingerprint of the PC’s public key, which listeners check.</summary>
	public string Fingerprint => ListenerKeys.Fingerprint(_identityPublic);

	/// <summary>The page’s address, without the key: what the window shows.</summary>
	public string? Link => Address is null ? null : $"{(Https ? "https" : "http")}://{Address}:{Port}/";

	/// <summary>
	/// The page’s address with a one-time code and the fingerprint after the #, which browsers never send: what the QR code
	/// holds. It changes once a device has used the code, and every few minutes.
	/// </summary>
	public string? JoinLink => Link is null ? null : $"{Link}#c={_access.Code}&f={Fingerprint}";

	/// <summary>Where a listener downloads the HTTPS authority’s certificate, over plain HTTP; null without HTTPS.</summary>
	public string? AuthorityLink => Https && Address is not null ? $"http://{Address}:{Port}/{ListenerServer.AuthorityFile}" : null;

	/// <summary>The HTTPS authority’s SHA-256 fingerprint; empty without HTTPS.</summary>
	public string AuthorityFingerprint { get; private set; } = "";

	/// <summary>The HTTPS authority’s SHA-1 thumbprint, as Windows shows it; empty without HTTPS.</summary>
	public string AuthorityThumbprint { get; private set; } = "";

	/// <summary>
	/// Starts listening on the address, on the saved port or the next free one. Sets <see cref="Problem"/> when it cannot. The
	/// settings keep the port it listens on, so the page’s address stays the same between runs: save them after. When every port tried
	/// is taken, the saved one stays, to be tried first again next time.
	/// </summary>
	public void Start(IPAddress address)
	{
		Stop();
		X509Certificate2? certificate = null;
		byte[]? authority = null;
		if (Https)
		{
			try
			{
				var certificates = new ListenerCertificates(_keyName, _settings.Authority);
				_settings.Authority = certificates.AuthorityText;
				certificate = certificates.CreateServerCertificate(address);
				authority = certificates.Authority.RawData;
				AuthorityFingerprint = certificates.AuthorityFingerprint;
				AuthorityThumbprint = certificates.AuthorityThumbprint;
			}
			catch (CryptographicException ex)
			{
				Problem = $"Windows did not make the HTTPS certificate: {ex.Message}";
				return;
			}
		}
		var port = _settings.Port;
		for (var i = 0; i < PortsTried; i++)
		{
			var server = new ListenerServer(this, address, port, certificate, authority);
			try
			{
				server.Start();
				_server = server;
				_settings.Port = port;
				Address = address;
				return;
			}
			// Windows denies access to a port that another program keeps for itself on every address, or that Windows has reserved.
			catch (SocketException ex) when (ex.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
			{
				server.Dispose();
				port = port >= ushort.MaxValue ? 1024 : port + 1;
			}
			catch (SocketException ex)
			{
				server.Dispose();
				Problem = $"Windows did not let Audio Mirror listen on {address}: {ex.Message}";
				return;
			}
		}
		Problem = "Every port Audio Mirror tried is in use by another program or reserved by Windows.";
	}

	/// <summary>Stops listening and disconnects every listener, and any whose handshake is still under way.</summary>
	public void Stop()
	{
		_server?.Dispose();
		(_server, Address, Problem) = (null, null, null);
		(AuthorityFingerprint, AuthorityThumbprint) = ("", "");
		DisconnectAll();
	}

	public void Dispose() => Stop();

	/// <summary>
	/// Takes another access key, a new random one or one the user typed, and forgets every device: each is disconnected and
	/// needs the QR code or the new key to come back.
	/// </summary>
	/// <param name="accessKey">The key as the user reads it: from <see cref="ListenerKeys.NewAccessKey"/>, or a password of
	/// the user’s own from <see cref="ListenerKeys.ParseTyped"/>.</param>
	public void SetKey(string accessKey)
	{
		_access.SetKey(accessKey);
		DisconnectAll();
	}

	/// <summary>Disconnects every listener: one whose handshake is still under way is not let in either.</summary>
	private void DisconnectAll()
	{
		ListenerSession[] sessions;
		lock (_lock)
		{
			_generation++;
			sessions = _sessions.ToArray();
		}
		foreach (var session in sessions)
			session.Close();
	}

	/// <summary>Forgets one device and disconnects it: it needs the QR code or the access key to come back.</summary>
	public void Forget(string listenerId)
	{
		_access.Forget(listenerId);
		ListenerSession? session;
		lock (_lock)
			session = _sessions.FirstOrDefault(s => s.Id == listenerId);
		session?.Close();
	}

	/// <summary>Whether a listener plays, and its extra delay to line it up with slower devices.</summary>
	public void SetChoice(string listenerId, bool enabled, int delayMilliseconds)
	{
		lock (_lock)
		{
			if (_choices.TryGetValue(listenerId, out var old) && old == (enabled, delayMilliseconds))
				return;
			_choices[listenerId] = (enabled, delayMilliseconds);
			if (_sessions.FirstOrDefault(s => s.Id == listenerId) is { } session)
				SendConfig(session);
		}
		UpdateListeners();
	}

	/// <summary>The listeners connected now.</summary>
	public IReadOnlyList<ListenerSession> Connected
	{
		get { lock (_lock) return _sessions.ToArray(); }
	}

	/// <summary>What each connected listener is doing, for the window.</summary>
	public TargetStatus[] GetStatus()
	{
		lock (_lock)
		{
			return _sessions.Select(s =>
			{
				// A listener reports every second: one that has not yet, a few seconds after joining, is as silent as one that says so.
				var waiting = IsEnabled(s) && !s.Playing && (s.Reported || SteadyClock.UtcNow - s.Since > ReportGrace);
				return new TargetStatus
				{
					DeviceId = s.Id,
					Playing = s.Playing,
					BufferMilliseconds = s.BufferMilliseconds,
					Dropouts = s.Dropouts,
					LeastDelayMilliseconds = s.LeastDelay,
					Problem = waiting ? "Not playing: press ‘Listen’ in its browser, and keep the page open." : null,
					IsWaiting = waiting,
				};
			}).ToArray();
		}
	}

	/// <summary>The source’s sound format: called on the audio thread when recording starts.</summary>
	public void SetFormat(WaveFormatExtensible format)
	{
		_recordingStarted = true;
		_mix = AudioDevices.IsFloat(format) ? StereoMix.For(format) : Array.Empty<(float, float)>();
		lock (_lock)
		{
			if (_sampleRate == (int)format.SamplesPerSec)
				return;
			_sampleRate = (int)format.SamplesPerSec;
			foreach (var session in _sessions)
				SendConfig(session);
		}
	}

	/// <summary>
	/// Sends a recorded packet to every enabled listener as 16-bit stereo. Called on the audio thread, so it only converts and
	/// queues.
	/// </summary>
	/// <param name="pulsesId">The listener that gets pulses in place of the packet, to measure its lag; null when none does.</param>
	/// <param name="pulses">The pulses’ samples, in the packet’s format; zero for silence.</param>
	public void Write(IntPtr data, int frames, bool silent, bool resumed, string? pulsesId = null, IntPtr pulses = default)
	{
		var listeners = _listeners;
		if (listeners.Length == 0 || _mix.Length == 0)
			return;
		var start = resumed || _recordingStarted;
		var message = NewMessage(data, frames, silent, start);
		foreach (var listener in listeners)
			listener.EnqueueAudio(listener.Id == pulsesId ? NewMessage(pulses, frames, pulses == IntPtr.Zero, start) : message);
		_recordingStarted = false;
		_place += (uint)frames;
	}

	/// <summary>A packet’s message: its channels mixed into stereo, as 16-bit samples.</summary>
	private unsafe byte[] NewMessage(IntPtr data, int frames, bool silent, bool start)
	{
		var message = ListenerSession.NewAudioMessage(_place, frames);
		if (start)
			message[1] = ListenerSession.StartFlag;
		if (silent)
			return message;
		var mix = _mix;
		var samples = (float*)data;
		fixed (byte* bytes = message)
		{
			var output = (short*)(bytes + ListenerSession.AudioHead);
			for (var f = 0; f < frames; f++)
			{
				float left = 0, right = 0;
				foreach (var part in mix)
				{
					left += *samples * part.Left;
					right += *samples++ * part.Right;
				}
				*output++ = ToSample(left);
				*output++ = ToSample(right);
			}
		}
		return message;
	}

	/// <summary>
	/// Serves a connection until it ends, when its listener proves it may listen: called by the web server on the connection’s
	/// thread. A device that joined with a one-time code or the access key is only made known: it connects again with its own key.
	/// </summary>
	/// <param name="admitted">Called once the listener has proved it.</param>
	/// <returns>False when it was not let in.</returns>
	internal bool Serve(ListenerSession session, Action admitted)
	{
		int generation;
		lock (_lock)
		{
			// The web server took the connection just before listening stopped.
			if (_server is null)
				return false;
			generation = _generation;
		}
		ListenerProof? proof;
		try
		{
			proof = session.Handshake(_access, _identityPrivate, _identityPublic);
		}
		catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is ObjectDisposedException)
		{
			return false;
		}
		if (proof is null)
			return false;
		admitted();
		if (proof == ListenerProof.OwnKey)
			Run(session, generation);
		else
			Paired?.Invoke(this, session);
		return true;
	}

	/// <summary>Runs an admitted listener’s connection until it ends.</summary>
	/// <param name="generation">As the handshake began: a listener whose handshake began before listening stopped or the key
	/// changed is not let in.</param>
	private void Run(ListenerSession session, int generation)
	{
		ListenerSession? older = null;
		var current = false;
		lock (_lock)
		{
			current = generation == _generation && _access.IsKnown(session.Id, session.PublicKey);
			if (current)
			{
				// One connection per listener: a page opened again replaces the old one.
				older = _sessions.FirstOrDefault(s => s.Id == session.Id);
				if (older is not null)
					_sessions.Remove(older);
				_sessions.Add(session);
				SendConfig(session);
			}
		}
		if (!current)
		{
			session.Close();
			return;
		}
		older?.Close();
		UpdateListeners();
		Joined?.Invoke(this, session);
		try
		{
			session.Run();
		}
		finally
		{
			bool removed;
			lock (_lock)
				removed = _sessions.Remove(session);
			UpdateListeners();
			if (removed)
				Left?.Invoke(this, session);
		}
	}

	private bool IsEnabled(ListenerSession session) => _choices.TryGetValue(session.Id, out var c) && c.Enabled;

	/// <summary>
	/// Tells the listener the sample rate, and whether it plays and its delay, as the window last chose; silent until it has chosen.
	/// Under <see cref="_lock"/>, so that an older message never overtakes a newer one.
	/// </summary>
	private void SendConfig(ListenerSession session)
	{
		var choice = _choices.TryGetValue(session.Id, out var c) ? c : default;
		session.EnqueueConfig(_sampleRate, choice.Delay, choice.Enabled);
	}

	private void UpdateListeners()
	{
		lock (_lock)
			_listeners = _sessions.Where(s => !s.IsClosed && IsEnabled(s)).ToArray();
	}

	private static short ToSample(float value)
		=> (short)Math.Round(Math.Max(-1f, Math.Min(1f, value)) * short.MaxValue);
}
