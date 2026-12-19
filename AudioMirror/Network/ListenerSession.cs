using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace JocysCom.AudioMirror.Network;

/// <summary>
/// One listener’s connection, once its WebSocket is open. A handshake lets the listener in: both sides make a fresh key pair,
/// and from the two pairs and each side’s own lasting key pair they work out the same secret, which never crosses the network.
/// So each proves it holds its own private key: the PC the one whose fingerprint the QR code carries, the listener the one
/// the PC knows. A listener the PC does not know yet mixes in the QR code’s one-time code, or the access key typed on it, and
/// proves that too; the connection then only makes it known. Otherwise every message is encrypted and checked with keys made
/// from that secret (XSalsa20-Poly1305), so someone recording the Wi-Fi hears nothing, and a recording stays unreadable even
/// if a key leaks later. The listener’s page does the other half (link.js).
/// </summary>
internal sealed class ListenerSession
{
	/// <summary>
	/// The version of all the messages below. The page’s scripts have the same numbers (link.js, player.js): change them together,
	/// and this one with them.
	/// </summary>
	public const byte Version = 3;

	// The handshake’s messages, then the sealed messages that carry everything else.
	public const byte ClientHello = 1;
	public const byte ServerHello = 2;
	public const byte ClientProof = 3;
	public const byte ServerProof = 4;
	public const byte Sealed = 5;

	/// <summary>
	/// Instead of <see cref="ServerProof"/>: the listener is not let in. After it, 1 when the key typed was not checked, as too many
	/// wrong ones came before, otherwise 0.
	/// </summary>
	public const byte Refused = 6;

	/// <summary>The bytes of a listener’s first message: the type, the version, the proof, its ID, its own public key and a fresh one.</summary>
	public const int HelloLength = 3 + 16 + 32 + 32;

	// What a sealed message holds: the PC sends the first three, the listener the last.
	public const byte AudioMessage = 0x10;
	public const byte ConfigMessage = 0x11;

	/// <summary>The PC’s answer to a status message: without one for a while, the page knows that the PC is gone.</summary>
	public const byte AnswerMessage = 0x12;
	public const byte StatusMessage = 0x20;

	/// <summary>
	/// The first flag of an audio message: playing starts afresh here, as after a pause. The page does so after each config message
	/// by itself.
	/// </summary>
	public const byte StartFlag = 1;

	/// <summary>
	/// An audio message’s bytes before its samples: the type, the flags and the place of its first frame in the sound, which tells
	/// the listener how much sound was lost before it.
	/// </summary>
	public const int AudioHead = 6;

	/// <summary>The start of every listener’s ID, which tells its settings from a device’s.</summary>
	public const string IdPrefix = "listener:";

	/// <summary>
	/// About half a second of 10 ms packets, queued beyond the listener’s delay: a listener further behind loses the oldest, which
	/// would come too late to play.
	/// </summary>
	private const int MaxQueue = 50;

	private static readonly byte[] Label = Encoding.ASCII.GetBytes("AudioMirror " + Version);

	private readonly WebSocket _socket;
	private readonly object _lock = new();

	/// <summary>Sound waiting to be sent, oldest first.</summary>
	private readonly Queue<byte[]> _queue = new();

	/// <summary>The latest config message, sent before any sound; null once sent.</summary>
	private byte[]? _config;

	/// <summary>The listener’s last status message has no answer yet.</summary>
	private bool _answerDue;

	private readonly AutoResetEvent _queued = new(false);
	private byte[] _sendKey = Array.Empty<byte>();
	private byte[] _receiveKey = Array.Empty<byte>();
	private ulong _sendCounter;
	private ulong _receiveCounter;
	private volatile bool _closed;

	/// <summary>The next packet sent starts playing afresh: the first of all, the first after a config message, and after a lost start.</summary>
	private bool _restart = true;

	/// <summary>The listener’s delay, as last sent to it, and what its network’s hiccups need.</summary>
	private readonly HiccupMeter _hiccups = new();

	public ListenerSession(WebSocket socket, IPAddress address, string userAgent)
	{
		_socket = socket;
		Name = DescribeDevice(userAgent, address);
	}

	/// <summary><see cref="IdPrefix"/> and the listener’s own random ID, which its page keeps, so it keeps its settings between visits.</summary>
	public string Id { get; private set; } = "";

	/// <summary>The listener’s own public key, whose private key it has proved it holds.</summary>
	public byte[] PublicKey { get; private set; } = Array.Empty<byte>();

	/// <summary>The kind of device and browser, and its address: “Android (Chrome) at 192.168.1.35”.</summary>
	public string Name { get; }

	/// <summary>Sound waiting to play on the listener, in milliseconds, as the listener last said.</summary>
	public int BufferMilliseconds { get; private set; }

	/// <summary>Times the listener ran out of sound, as it last said.</summary>
	public int Dropouts { get; private set; }

	/// <summary>
	/// The delay that the listener’s sound needs to stay whole through its network’s hiccups, in milliseconds; 0 while the delay it
	/// has is enough.
	/// </summary>
	public int LeastDelay => _hiccups.LeastDelay;

	/// <summary>
	/// The delay that would have been enough for all the sound so far, in milliseconds; null until there was enough of it to tell.
	/// </summary>
	public int? CalmDelay => _hiccups.CalmDelay;

	/// <summary>The listener’s page plays sound: false while it is stopped, or the browser has suspended it, as when it is in the background.</summary>
	public bool Playing { get; private set; }

	/// <summary>The listener has reported at least once: until then <see cref="Playing"/> says nothing.</summary>
	public bool Reported { get; private set; }

	/// <summary>When the listener connected, by the <see cref="SteadyClock"/>.</summary>
	public DateTime Since { get; } = SteadyClock.UtcNow;

	public bool IsClosed => _closed;

	/// <summary>
	/// Lets the listener in, or not, by four messages, each with its type first:
	/// 1. The listener: the version, how it proves that it may listen, its ID, its own public key and a fresh one.
	/// 2. The PC: the version, its own public key and a fresh one.
	/// 3. The listener: its proof, which only the holder of both its private keys can make.
	/// 4. The PC: its own proof, or <see cref="Refused"/>.
	/// The proofs, and the keys for everything after them, are made from all that was said, from the one-time code or access key of
	/// a listener not known yet, and from the three secrets that the key pairs share: fresh with fresh, the PC’s own with the
	/// listener’s fresh, the PC’s fresh with the listener’s own. The page does it in the same order (link.js), and so do the tests
	/// (TestBrowser.cs).
	/// </summary>
	/// <returns>How it proved it may listen; null when it did not, or broke the protocol.</returns>
	public ListenerProof? Handshake(ListenerAccess access, byte[] identityPrivate, byte[] identityPublic)
	{
		var hello = _socket.Receive();
		if (hello is null || hello.Length < 2 || hello[0] != ClientHello)
			return null;
		if (hello[1] != Version)
		{
			// A page left open since another version of Audio Mirror: the answer tells it so, or it would try again and again.
			_socket.Send(new[] { ServerHello, Version });
			return null;
		}
		if (hello.Length != HelloLength)
			return null;
		var kind = (ListenerProof)hello[2];
		var listenerId = Slice(hello, 3, 16);
		var listenerOwn = Slice(hello, 19, 32);
		var listenerFresh = Slice(hello, 51, 32);
		var freshPrivate = ListenerKeys.NewPrivateKey();
		var freshPublic = Nacl.ScalarMultBase(freshPrivate);
		_socket.Send(Concat(new[] { ServerHello, Version }, identityPublic, freshPublic));
		var shared = new[]
		{
			Nacl.ScalarMult(freshPrivate, listenerFresh),
			Nacl.ScalarMult(identityPrivate, listenerFresh),
			Nacl.ScalarMult(freshPrivate, listenerOwn),
		};
		// A listener’s key that makes a shared secret of zeros would make the keys predictable.
		if (shared.Any(s => s.All(b => b == 0)))
			return null;
		var said = Concat(Label, new[] { (byte)kind }, listenerId, listenerOwn, listenerFresh, identityPublic, freshPublic,
			shared[0], shared[1], shared[2]);
		var proof = _socket.Receive();
		if (proof is null || proof.Length != 33 || proof[0] != ClientProof)
			return null;
		var id = IdPrefix + BitConverter.ToString(listenerId).Replace("-", "").ToLowerInvariant();
		foreach (var text in access.GetSecrets(kind, id, listenerOwn))
		{
			byte[] secret;
			using (var hmac = new HMACSHA512(Encoding.UTF8.GetBytes(text)))
				secret = hmac.ComputeHash(said);
			var proofs = Derive(secret, 2);
			if (!FixedTimeEquals(Slice(proof, 1, 32), Slice(proofs, 0, 32)))
				continue;
			if (!access.Accept(kind, text, id, listenerOwn))
				break;
			var keys = Derive(secret, 1);
			_sendKey = Slice(keys, 0, 32);
			_receiveKey = Slice(keys, 32, 32);
			Id = id;
			PublicKey = listenerOwn;
			_socket.Send(Concat(new[] { ServerProof }, Slice(proofs, 32, 32)));
			return kind;
		}
		var paused = kind == ListenerProof.AccessKey && !access.CountWrongKey();
		_socket.Send(new[] { Refused, (byte)(paused ? 1 : 0) });
		return null;
	}

	/// <summary>Sends the queued messages on a thread of its own, and reads the listener’s status here, until either side closes.</summary>
	public void Run()
	{
		var sender = new Thread(SendQueued) { IsBackground = true, Name = "Audio Mirror listener" };
		sender.Start();
		try
		{
			while (!_closed)
			{
				var message = _socket.Receive();
				if (message is null)
					break;
				var status = Open(message);
				if (status.Length >= 10 && status[0] == StatusMessage)
				{
					BufferMilliseconds = status[1] | status[2] << 8;
					Dropouts = status[3] | status[4] << 8 | status[5] << 16 | status[6] << 24;
					Playing = status[7] != 0;
					_hiccups.Add((short)(status[8] | status[9] << 8), SteadyClock.UtcNow);
					Reported = true;
					lock (_lock)
						_answerDue = true;
					_queued.Set();
				}
			}
		}
		catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is ObjectDisposedException)
		{
			// The listener left, the network failed, or the listener broke the protocol: the connection ends either way.
		}
		finally
		{
			Close();
		}
	}

	/// <summary>A message for a packet of sound: its head, with room after it for 16-bit stereo samples.</summary>
	/// <param name="place">The place of the packet’s first frame in the sound.</param>
	public static byte[] NewAudioMessage(uint place, int frames)
	{
		var message = new byte[AudioHead + frames * 4];
		message[0] = AudioMessage;
		for (var i = 0; i < 4; i++)
			message[2 + i] = (byte)(place >> (8 * i));
		return message;
	}

	/// <summary>
	/// Queues a packet of sound, from <see cref="NewAudioMessage"/>. Called on the audio thread, so it only queues; the message
	/// may be shared with other listeners and is not changed.
	/// </summary>
	public void EnqueueAudio(byte[] message)
	{
		lock (_lock)
		{
			// A listener that cannot keep up loses the oldest sound, so it falls no further behind.
			if (_queue.Count >= MaxQueue + _hiccups.Delay / 10)
				_restart |= (_queue.Dequeue()[1] & StartFlag) != 0;
			_queue.Enqueue(message);
		}
		_queued.Set();
	}

	/// <summary>
	/// Tells the listener the sound’s sample rate, its extra delay and whether it plays. Playing starts afresh after it, so the
	/// sound still queued, made for the settings before, is dropped.
	/// </summary>
	public void EnqueueConfig(int sampleRate, int delayMilliseconds, bool enabled)
	{
		var message = new byte[8];
		message[0] = ConfigMessage;
		message[1] = (byte)sampleRate;
		message[2] = (byte)(sampleRate >> 8);
		message[3] = (byte)(sampleRate >> 16);
		message[4] = (byte)(sampleRate >> 24);
		message[5] = (byte)delayMilliseconds;
		message[6] = (byte)(delayMilliseconds >> 8);
		message[7] = (byte)(enabled ? 1 : 0);
		lock (_lock)
		{
			_config = message;
			_hiccups.Delay = delayMilliseconds;
			_queue.Clear();
			_restart = true;
		}
		_queued.Set();
	}

	/// <summary>
	/// Ends the connection at once, from any thread. It sends no closing message: a write to a device that has gone can take as
	/// long as the write timeout, and the window, which closes connections too, would wait as long.
	/// </summary>
	public void Close()
	{
		if (_closed)
			return;
		_closed = true;
		_queued.Set();
		_socket.Dispose();
	}

	/// <summary>A listener’s name in the list, which its page shows too: “Android (Chrome) at 192.168.1.35”.</summary>
	public static string DescribeDevice(string userAgent, IPAddress address) => $"{DescribeDevice(userAgent)} at {address}";

	/// <summary>
	/// “Android (Chrome)”, “iPhone (Safari)”, “Chromebook (Chrome)”: what the browser says it runs on, and which browser it is.
	/// </summary>
	public static string DescribeDevice(string userAgent)
	{
		// Android’s browsers name Linux too, and a Chromebook’s name X11 as Linux’s do: the more particular names come first.
		var device = userAgent.Contains("iPhone") ? "iPhone"
			: userAgent.Contains("iPad") ? "iPad"
			: userAgent.Contains("Android") ? "Android"
			: userAgent.Contains("CrOS") ? "Chromebook"
			: userAgent.Contains("Windows") ? "Windows"
			: userAgent.Contains("Mac OS") ? "Mac"
			: userAgent.Contains("Linux") ? "Linux"
			: "Device";
		var browser = userAgent.Contains("Edg") ? "Edge"
			: userAgent.Contains("Firefox") || userAgent.Contains("FxiOS") ? "Firefox"
			: userAgent.Contains("CriOS") || userAgent.Contains("Chrome") ? "Chrome"
			: userAgent.Contains("Safari") ? "Safari"
			: "browser";
		return $"{device} ({browser})";
	}

	/// <summary>The nonce for a message: its number in its direction. Each direction has its own key, so no nonce repeats.</summary>
	public static byte[] Nonce(ulong counter)
	{
		var nonce = new byte[Nacl.NonceBytes];
		for (var i = 0; i < 8; i++)
			nonce[i] = (byte)(counter >> (8 * i));
		return nonce;
	}

	/// <summary>A key or proof made from the shared secret: HMAC-SHA512 of a label byte.</summary>
	public static byte[] Derive(byte[] secret, byte label)
	{
		using var hmac = new HMACSHA512(secret);
		return hmac.ComputeHash(new[] { label });
	}

	public static byte[] Concat(params byte[][] parts)
	{
		var result = new byte[parts.Sum(p => p.Length)];
		var offset = 0;
		foreach (var part in parts)
		{
			Buffer.BlockCopy(part, 0, result, offset, part.Length);
			offset += part.Length;
		}
		return result;
	}

	public static byte[] Slice(byte[] source, int offset, int count)
	{
		var result = new byte[count];
		Buffer.BlockCopy(source, offset, result, 0, count);
		return result;
	}

	/// <summary>Compares two proofs in the same time whatever they hold, so the time taken reveals nothing.</summary>
	private static bool FixedTimeEquals(byte[] a, byte[] b)
	{
		if (a.Length != b.Length)
			return false;
		var difference = 0;
		for (var i = 0; i < a.Length; i++)
			difference |= a[i] ^ b[i];
		return difference == 0;
	}

	private void SendQueued()
	{
		try
		{
			while (!_closed)
			{
				_queued.WaitOne();
				while (!_closed && NextMessage() is { } message)
				{
					var box = Nacl.SecretBox(message, Nonce(_sendCounter++), _sendKey);
					_socket.Send(Concat(new[] { Sealed }, box));
				}
			}
		}
		catch (Exception)
		{
			// The connection failed, however it did: only this listener’s connection ends, never the program, and the reading
			// side sees it too.
		}
		finally
		{
			Close();
		}
	}

	/// <summary>The next message to send: the settings first, then the answer, then the oldest sound; null when none waits.</summary>
	internal byte[]? NextMessage()
	{
		lock (_lock)
		{
			if (_config is { } config)
			{
				_config = null;
				return config;
			}
			if (_answerDue)
			{
				_answerDue = false;
				return new[] { AnswerMessage };
			}
			if (_queue.Count == 0)
				return null;
			var sound = _queue.Dequeue();
			if (_restart)
			{
				_restart = false;
				// A copy, as other listeners may share the message.
				sound = (byte[])sound.Clone();
				sound[1] |= StartFlag;
			}
			return sound;
		}
	}

	/// <summary>Opens a sealed message from the listener.</summary>
	/// <exception cref="InvalidDataException">The message is not sealed, or not sealed with this listener’s key.</exception>
	private byte[] Open(byte[] message)
	{
		if (message.Length < 1 + Nacl.MacBytes || message[0] != Sealed)
			throw new InvalidDataException("A sealed message was expected.");
		return Nacl.SecretBoxOpen(Slice(message, 1, message.Length - 1), Nonce(_receiveCounter++), _receiveKey)
			?? throw new InvalidDataException("The message did not open with the listener’s key.");
	}
}
