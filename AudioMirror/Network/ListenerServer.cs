using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using JocysCom.ClassLibrary.Controls.Themes;

namespace JocysCom.AudioMirror.Network;

/// <summary>
/// The small web server browsers listen through. It serves only the player page, its icon, scripts and videos, the HTTPS
/// authority’s certificate and the WebSocket the sound goes over: no file, setting or control of the PC can be reached through
/// it. It accepts only connections from local network addresses, a few at a time from each, a page or WebSocket only for its own
/// address, and refuses an address for a while after repeated failed handshakes. A connection that has not proved itself
/// within a few seconds is closed, however slowly it sends. HTTPS and plain HTTP share one port: a TLS connection starts with
/// the byte 0x16, an HTTP request with a letter.
/// </summary>
internal sealed class ListenerServer : IDisposable
{
	/// <summary>
	/// Room for many listeners, each holding its sound’s connection, and for several pages loading at once: a browser opens up to
	/// six connections for a page’s files and keeps them for a few seconds.
	/// </summary>
	private const int MaxConnections = 64;

	/// <summary>Up to six that a browser opens for the page’s files, one for the sound, and one to spare.</summary>
	private const int MaxConnectionsPerAddress = 8;

	private const int MaxHead = 8192;
	private const int FailuresAllowed = 5;
	private const int RequestTimeout = 10_000;

	/// <summary>Where the page’s own files are in the program.</summary>
	private const string WebFolder = "Network.Web.";

	/// <summary>The HTTPS authority’s certificate, as devices download it and save it.</summary>
	public const string AuthorityFile = "JocysComAudioMirror.crt";

	/// <summary>
	/// How long a connection may take from connecting to proving that it may listen; a page’s own requests end well within it.
	/// Sending slowly holds no connection open longer.
	/// </summary>
	private const int AdmissionTimeout = 15_000;

	/// <summary>
	/// A listener’s page reports every second, but a browser may slow a page’s timers to once a minute while it is in the
	/// background: a listener silent for this long is gone.
	/// </summary>
	private const int ListenerTimeout = 150_000;

	private static readonly TimeSpan FailureWindow = TimeSpan.FromMinutes(1);
	private static readonly TimeSpan BlockTime = TimeSpan.FromMinutes(5);

	private readonly ListenerHub _hub;
	private readonly TcpListener _tcpListener;
	private readonly string _host;
	private readonly string _contentPolicy;
	private readonly X509Certificate2? _certificate;
	private readonly byte[]? _authority;

	/// <summary>Each address’s failed handshakes in its latest minute, and until when it is refused.</summary>
	private readonly Dictionary<IPAddress, (int Count, DateTime First, DateTime BlockedUntil)> _failures = new();

	/// <summary>Each address’s open connections, which also locks <see cref="_connections"/>.</summary>
	private readonly Dictionary<IPAddress, int> _open = new();

	private int _connections;

	private volatile bool _stopped;

	/// <param name="certificate">The PC’s certificate for HTTPS, with its private key; null to serve plain HTTP only.</param>
	/// <param name="authority">The authority’s certificate that listeners install for HTTPS; null without HTTPS.</param>
	public ListenerServer(ListenerHub hub, IPAddress address, int port, X509Certificate2? certificate, byte[]? authority)
	{
		_hub = hub;
		_tcpListener = new TcpListener(address, port);
		_host = $"{address}:{port}";
		_certificate = certificate;
		_authority = authority;
		// The page runs only its own scripts, connects only to this PC, and plays only its own silence: a sound made in the page, and
		// the two videos, loaded as blobs.
		_contentPolicy = "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; media-src blob:; "
			+ $"connect-src 'self' ws://{_host} wss://{_host}; frame-ancestors 'none'";
	}

	/// <exception cref="SocketException">The port is in use, or the address is no longer the PC’s.</exception>
	public void Start()
	{
		_tcpListener.Start();
		new Thread(Accept) { IsBackground = true, Name = "Audio Mirror web server" }.Start();
	}

	/// <summary>
	/// Takes no more connections. Those open end by themselves: a page’s within its time, a listener’s when the hub closes it.
	/// </summary>
	public void Dispose()
	{
		_stopped = true;
		_tcpListener.Stop();
	}

	private void Accept()
	{
		while (!_stopped)
		{
			TcpClient client;
			IPAddress remote;
			try
			{
				client = _tcpListener.AcceptTcpClient();
			}
			catch (Exception ex) when (ex is SocketException || ex is ObjectDisposedException || ex is InvalidOperationException)
			{
				// Stopped, or one connection failed before it was accepted, as one a device reset: the next is accepted. The pause
				// keeps a failure that lasts from taking up the processor.
				if (!_stopped)
					Thread.Sleep(100);
				continue;
			}
			try
			{
				remote = ((IPEndPoint)client.Client.RemoteEndPoint).Address;
			}
			catch (Exception ex) when (ex is SocketException || ex is ObjectDisposedException)
			{
				// Gone already.
				client.Close();
				continue;
			}
			if (!LocalNetwork.IsLocal(remote) || IsBlocked(remote) || !TryOpen(remote))
			{
				client.Close();
				continue;
			}
			new Thread(() => Serve(client, remote)) { IsBackground = true, Name = "Audio Mirror connection" }.Start();
		}
	}

	private void Serve(TcpClient client, IPAddress remote)
	{
		// Closing the connection ends any read it waits in.
		using var deadline = new Timer(_ => client.Close(), null, AdmissionTimeout, Timeout.Infinite);
		try
		{
			using (client)
			{
				// Each packet of sound goes at once, rather than waiting for the listener to confirm the one before.
				client.NoDelay = true;
				var network = client.GetStream();
				network.ReadTimeout = RequestTimeout;
				network.WriteTimeout = RequestTimeout;
				var first = network.ReadByte();
				if (first < 0)
					return;
				Stream stream = new PrefixStream(network, (byte)first);
				var secure = first == 0x16;
				if (secure)
				{
					if (_certificate is null)
						return;
					var ssl = new SslStream(stream, false);
					ssl.AuthenticateAsServer(_certificate, false, SslProtocols.None, false);
					stream = ssl;
				}
				using (stream)
				{
					while (ReadHead(stream) is { } head)
					{
						if (!Respond(stream, head, secure, remote, network, deadline))
							break;
					}
				}
			}
		}
		catch (Exception)
		{
			// However the connection failed, as when the device left, timed out or sent something that is not HTTP, or Windows
			// could not set up TLS, only this connection ends: nothing that comes from the network may end the program.
		}
		finally
		{
			Closed(remote);
		}
	}

	/// <summary>Answers one request.</summary>
	/// <param name="deadline">Closes the connection unless a listener proves in time that it may listen.</param>
	/// <returns>True to read the next request on the same connection.</returns>
	private bool Respond(Stream stream, string head, bool secure, IPAddress remote, NetworkStream network, Timer deadline)
	{
		var lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
		var parts = lines[0].Split(' ');
		var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (var line in lines.Skip(1))
		{
			var colon = line.IndexOf(':');
			if (colon > 0)
				headers[line.Substring(0, colon).Trim()] = line.Substring(colon + 1).Trim();
		}
		// A request for another name, as from a web page that points a name of its own at this PC, is refused.
		if (parts.Length != 3 || parts[0] != "GET" || !headers.TryGetValue("Host", out var host) || host != _host)
			return Send(stream, 400, "Bad Request", "text/plain", Encoding.UTF8.GetBytes("Bad request."), keepOpen: false);
		var path = parts[1].Split('?')[0];
		headers.TryGetValue("User-Agent", out var agent);
		var https = _certificate is not null;
		switch (path)
		{
			case "/":
				// Over plain HTTP while the PC uses HTTPS: only how to install the authority.
				var page = https && !secure ? Encoding.UTF8.GetString(Resource(WebFolder + "install.html"))
					: Page(AppTheme.Choice, ListenerSession.DescribeDevice(agent ?? "", remote));
				return Send(stream, 200, "OK", "text/html; charset=utf-8", Encoding.UTF8.GetBytes(page));
			case "/favicon.ico":
				return SendResource(stream, "App.ico", "image/x-icon");
			case "/player.js":
			case "/link.js":
			case "/nacl-fast.min.js":
				return SendResource(stream, WebFolder + path.Substring(1), "text/javascript; charset=utf-8");
			case "/awake.webm":
				return SendResource(stream, WebFolder + "awake.webm", "video/webm");
			case "/awake.mp4":
				return SendResource(stream, WebFolder + "awake.mp4", "video/mp4");
			case "/" + AuthorityFile when _authority is not null:
				return Send(stream, 200, "OK", "application/x-x509-ca-cert", _authority,
					$"Content-Disposition: attachment; filename=\"{AuthorityFile}\"");
			case "/ws" when secure == https:
				var origin = (secure ? "https://" : "http://") + _host;
				if (!headers.TryGetValue("Origin", out var from) || from != origin
					|| !headers.TryGetValue("Sec-WebSocket-Key", out var key)
					|| !headers.TryGetValue("Upgrade", out var upgrade) || !upgrade.Equals("websocket", StringComparison.OrdinalIgnoreCase))
					return Send(stream, 403, "Forbidden", "text/plain", Encoding.UTF8.GetBytes("Forbidden."), keepOpen: false);
				var answer = "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
					+ $"Sec-WebSocket-Accept: {WebSocket.AcceptKey(key)}\r\n\r\n";
				var bytes = Encoding.ASCII.GetBytes(answer);
				stream.Write(bytes, 0, bytes.Length);
				stream.Flush();
				var session = new ListenerSession(new WebSocket(stream), remote, agent ?? "");
				var admitted = _hub.Serve(session, () =>
				{
					deadline.Change(Timeout.Infinite, Timeout.Infinite);
					network.ReadTimeout = ListenerTimeout;
				});
				if (!admitted)
					RecordFailure(remote);
				session.Close();
				return false;
			default:
				return Send(stream, 404, "Not Found", "text/plain", Encoding.UTF8.GetBytes("Not found."));
		}
	}

	private bool SendResource(Stream stream, string name, string type) => Send(stream, 200, "OK", type, Resource(name));

	/// <summary>A file kept in the program itself, by its name after the program’s namespace.</summary>
	private static byte[] Resource(string name)
	{
		using var resource = typeof(ListenerServer).Assembly.GetManifestResourceStream("JocysCom.AudioMirror." + name)!;
		using var body = new MemoryStream();
		resource.CopyTo(body);
		return body.ToArray();
	}

	/// <summary>
	/// The player page in the theme chosen on the Options tab: dark or light on every device, or on System as each device is
	/// set. The page’s dark look is a style for devices set to dark, which the other two choices make apply always or never.
	/// </summary>
	/// <param name="device">The device’s name in the list, for the page to show: it helps to tell the rows apart.</param>
	internal static string Page(ThemeType theme, string device)
	{
		const string asDeviceIsSet = "<style media=\"(prefers-color-scheme: dark)\">";
		var page = Encoding.UTF8.GetString(Resource(WebFolder + "index.html")).Replace("{device}", device);
		return theme switch
		{
			ThemeType.Dark => page.Replace(asDeviceIsSet, "<style media=\"all\">"),
			ThemeType.Light => page.Replace(asDeviceIsSet, "<style media=\"not all\">"),
			_ => page,
		};
	}

	private bool Send(Stream stream, int status, string reason, string type, byte[] body, string? extraHeader = null,
		bool keepOpen = true)
	{
		var head = new StringBuilder();
		head.Append($"HTTP/1.1 {status} {reason}\r\n");
		head.Append($"Content-Type: {type}\r\nContent-Length: {body.Length}\r\n");
		head.Append("Cache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\n");
		head.Append("Content-Security-Policy: ").Append(_contentPolicy).Append("\r\n");
		if (extraHeader is not null)
			head.Append(extraHeader).Append("\r\n");
		head.Append(keepOpen ? "Connection: keep-alive\r\n\r\n" : "Connection: close\r\n\r\n");
		var bytes = Encoding.ASCII.GetBytes(head.ToString());
		stream.Write(bytes, 0, bytes.Length);
		stream.Write(body, 0, body.Length);
		stream.Flush();
		return keepOpen;
	}

	/// <summary>The request line and headers, up to the empty line that ends them; null when the connection ends first.</summary>
	/// <exception cref="InvalidDataException">The head is longer than any browser’s.</exception>
	private static string? ReadHead(Stream stream)
	{
		var head = new MemoryStream();
		var matched = 0;
		while (true)
		{
			var b = stream.ReadByte();
			if (b < 0)
				return null;
			head.WriteByte((byte)b);
			if (head.Length > MaxHead)
				throw new InvalidDataException("The request is too long.");
			matched = b == (matched % 2 == 0 ? '\r' : '\n') ? matched + 1 : b == '\r' ? 1 : 0;
			if (matched == 4)
				return Encoding.ASCII.GetString(head.ToArray(), 0, (int)head.Length - 4);
		}
	}

	/// <summary>Counts a new connection; false when the address, or all of them, already have as many as allowed.</summary>
	private bool TryOpen(IPAddress remote)
	{
		lock (_open)
		{
			_open.TryGetValue(remote, out var count);
			if (count >= MaxConnectionsPerAddress || _connections >= MaxConnections)
				return false;
			_open[remote] = count + 1;
			_connections++;
			return true;
		}
	}

	private void Closed(IPAddress remote)
	{
		lock (_open)
		{
			_connections--;
			if (_open[remote] == 1)
				_open.Remove(remote);
			else
				_open[remote]--;
		}
	}

	private bool IsBlocked(IPAddress remote)
	{
		lock (_failures)
			return _failures.TryGetValue(remote, out var entry) && entry.BlockedUntil > SteadyClock.UtcNow;
	}

	/// <summary>
	/// Counts a failed handshake: an address with too many in a minute is refused for a while, which later failures do not
	/// shorten.
	/// </summary>
	private void RecordFailure(IPAddress remote)
	{
		lock (_failures)
		{
			var now = SteadyClock.UtcNow;
			_failures.TryGetValue(remote, out var entry);
			if (now - entry.First >= FailureWindow)
				entry = (0, now, entry.BlockedUntil);
			entry.Count++;
			if (entry.Count >= FailuresAllowed)
				entry.BlockedUntil = now + BlockTime;
			_failures[remote] = entry;
		}
	}

	/// <summary>A stream that first gives back the byte already read from it, which told TLS from HTTP.</summary>
	private sealed class PrefixStream : Stream
	{
		private readonly Stream _inner;
		private int _first;

		public PrefixStream(Stream inner, byte first)
		{
			_inner = inner;
			_first = first;
		}

		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => true;
		public override long Length => throw new NotSupportedException();
		public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

		public override int Read(byte[] buffer, int offset, int count)
		{
			if (_first < 0 || count == 0)
				return _inner.Read(buffer, offset, count);
			buffer[offset] = (byte)_first;
			_first = -1;
			return 1;
		}

		public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);
		public override void Flush() => _inner.Flush();
		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
		public override void SetLength(long value) => throw new NotSupportedException();

		protected override void Dispose(bool disposing)
		{
			if (disposing)
				_inner.Dispose();
			base.Dispose(disposing);
		}
	}
}
