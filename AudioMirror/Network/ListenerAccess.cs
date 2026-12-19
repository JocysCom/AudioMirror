using System.Text;

namespace JocysCom.AudioMirror.Network;

/// <summary>How a device asks to be let in: link.js has the same numbers.</summary>
internal enum ListenerProof : byte
{
	/// <summary>With its own key, which the PC knows: the only way to the sound.</summary>
	OwnKey = 0,

	/// <summary>With the one-time code from the QR code: the PC then knows the device’s own key.</summary>
	OneTimeCode = 1,

	/// <summary>With the access key typed on the device: the PC then knows the device’s own key.</summary>
	AccessKey = 2,
}

/// <summary>
/// Which devices may listen. Each has a key pair of its own, whose private key never leaves it: the PC keeps only the public
/// keys, so it can forget one device without the others. A device becomes known once, with the one-time code its camera read
/// from the QR code, or with the access key typed on it. Used from every connection’s thread.
/// </summary>
internal sealed class ListenerAccess
{
	/// <summary>The QR code changes this often while nobody uses it, so it rarely changes just as it is scanned.</summary>
	public static readonly TimeSpan CodeRenewal = TimeSpan.FromMinutes(5);

	/// <summary>How long a one-time code works: the last one still does for a while after the QR code has changed.</summary>
	public static readonly TimeSpan CodeLife = TimeSpan.FromMinutes(10);

	/// <summary>
	/// The wrong keys checked within <see cref="KeyPause"/>, whatever addresses they come from: a device can change its address as
	/// often as it likes.
	/// </summary>
	public const int WrongKeysAllowed = 20;

	/// <summary>How long no typed key is checked after too many wrong ones: known devices and one-time codes get in as before.</summary>
	public static readonly TimeSpan KeyPause = TimeSpan.FromHours(1);

	private readonly ListenerSettings _settings;
	private readonly Func<DateTime> _now;
	private readonly object _lock = new();
	private readonly List<OneTimeCode> _codes = new();
	private string _key;

	/// <summary>
	/// The wrong keys counted, and when the first of them came; once there are too many, when the last came: the pause runs from then.
	/// </summary>
	private int _wrongKeys;
	private DateTime _wrongKeysSince;

	/// <param name="settings">The settings; a new access key and known devices go into them, so save them after.</param>
	/// <param name="now">The time, for a test to set it; <see cref="SteadyClock"/> without one.</param>
	public ListenerAccess(ListenerSettings settings, Func<DateTime>? now = null)
	{
		_settings = settings;
		_now = now ?? (() => SteadyClock.UtcNow);
		var key = ListenerKeys.Unprotect(settings.AccessKey);
		_key = key is null ? ListenerKeys.NewAccessKey() : Encoding.UTF8.GetString(key);
		settings.AccessKey = ListenerKeys.Protect(Encoding.UTF8.GetBytes(_key));
	}

	/// <summary>Too many wrong keys came: typed ones are not checked for a while. Raised on a connection’s thread.</summary>
	public event EventHandler? KeysPaused;

	/// <summary>The access key, as the user reads it.</summary>
	public string Key
	{
		get
		{
			lock (_lock)
				return _key;
		}
	}

	/// <summary>The one-time code for the QR code: a new one once the last is used, or getting old.</summary>
	public string Code
	{
		get
		{
			lock (_lock)
			{
				var now = _now();
				_codes.RemoveAll(c => now - c.Made >= CodeLife);
				if (_codes.LastOrDefault() is { UsedBy: null } last && now - last.Made < CodeRenewal)
					return last.Text;
				var code = new OneTimeCode(ListenerKeys.ToBase64Url(ListenerKeys.RandomBytes(16)), now);
				_codes.Add(code);
				return code.Text;
			}
		}
	}

	/// <summary>Changes the access key, and forgets every device and one-time code.</summary>
	public void SetKey(string key)
	{
		lock (_lock)
		{
			_key = key;
			_wrongKeys = 0;
			_settings.AccessKey = ListenerKeys.Protect(Encoding.UTF8.GetBytes(key));
			_codes.Clear();
			// A new list each time, as the window may be saving the old one.
			_settings.Known = new();
		}
	}

	/// <summary>Forgets one device: neither its own key nor the one-time code it joined with lets it in again.</summary>
	public void Forget(string listenerId)
	{
		lock (_lock)
		{
			_codes.RemoveAll(c => c.UsedBy == listenerId);
			_settings.Known = _settings.Known.Where(k => k.Id != listenerId).ToList();
		}
	}

	public bool IsKnown(string listenerId, byte[] publicKey)
	{
		lock (_lock)
			return FindKnown(listenerId, publicKey);
	}

	/// <summary>Counts a wrong key, whichever device typed it.</summary>
	/// <returns>False while typed keys are not checked, as it may have been the right one.</returns>
	public bool CountWrongKey()
	{
		lock (_lock)
		{
			if (AreKeysPaused)
				return false;
			var now = _now();
			if (now - _wrongKeysSince >= KeyPause)
				_wrongKeys = 0;
			_wrongKeys++;
			if (_wrongKeys is 1 or WrongKeysAllowed)
				_wrongKeysSince = now;
			if (_wrongKeys < WrongKeysAllowed)
				return true;
		}
		KeysPaused?.Invoke(this, EventArgs.Empty);
		return true;
	}

	/// <summary>
	/// The secrets a device that asks this way may prove, besides its own key: the key typed, or each one-time code that still
	/// works. Empty when it cannot be let in.
	/// </summary>
	public IReadOnlyList<string> GetSecrets(ListenerProof proof, string listenerId, byte[] publicKey)
	{
		lock (_lock)
		{
			return proof switch
			{
				ListenerProof.OwnKey when FindKnown(listenerId, publicKey) => new[] { "" },
				ListenerProof.AccessKey when !AreKeysPaused => new[] { ListenerKeys.Normalize(_key) },
				ListenerProof.OneTimeCode => _codes.Where(c => Works(c, listenerId)).Select(c => c.Text).ToArray(),
				_ => Array.Empty<string>(),
			};
		}
	}

	/// <summary>
	/// Lets in a device that proved one of its secrets, and knows it from then on. The secret is checked again here: another
	/// device may have used the code in the meantime, or the user changed the key.
	/// </summary>
	public bool Accept(ListenerProof proof, string secret, string listenerId, byte[] publicKey)
	{
		lock (_lock)
		{
			if (!GetSecrets(proof, listenerId, publicKey).Contains(secret))
				return false;
			if (proof == ListenerProof.OwnKey)
				return true;
			var key = Convert.ToBase64String(publicKey);
			// No device takes another one’s place.
			if (_settings.Known.Any(k => k.Id == listenerId && k.PublicKey != key))
				return false;
			if (proof == ListenerProof.OneTimeCode)
				_codes.First(c => c.Text == secret).UsedBy = listenerId;
			if (!FindKnown(listenerId, publicKey))
				_settings.Known = new(_settings.Known) { new KnownListener { Id = listenerId, PublicKey = key } };
			return true;
		}
	}

	private bool AreKeysPaused => _wrongKeys >= WrongKeysAllowed && _now() - _wrongKeysSince < KeyPause;

	private bool FindKnown(string listenerId, byte[] publicKey)
	{
		var key = Convert.ToBase64String(publicKey);
		return _settings.Known.Any(k => k.Id == listenerId && k.PublicKey == key);
	}

	/// <summary>A code works for one device: again only for that one, whose connection may have failed before it heard the answer.</summary>
	private bool Works(OneTimeCode code, string listenerId)
		=> _now() - code.Made < CodeLife && (code.UsedBy is null || code.UsedBy == listenerId);

	private sealed class OneTimeCode
	{
		public OneTimeCode(string text, DateTime made)
		{
			Text = text;
			Made = made;
		}

		public string Text { get; }

		public DateTime Made { get; }

		/// <summary>The ID of the device it let in.</summary>
		public string? UsedBy { get; set; }
	}
}
