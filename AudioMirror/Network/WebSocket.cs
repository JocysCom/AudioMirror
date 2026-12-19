using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace JocysCom.AudioMirror.Network;

/// <summary>
/// The server side of a WebSocket connection (RFC 6455), over a stream that has already carried the HTTP upgrade request:
/// whole binary messages in and out. A listener sends only small messages, so a larger one, or a text message, ends the
/// connection.
/// </summary>
internal sealed class WebSocket : IDisposable
{
	/// <summary>The largest message a listener may send, in bytes.</summary>
	public const int MaxMessage = 4096;

	private const string AcceptGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
	private const int Continuation = 0x0;
	private const int Binary = 0x2;
	private const int Close = 0x8;
	private const int Ping = 0x9;
	private const int Pong = 0xA;

	private readonly Stream _stream;
	private readonly object _writeLock = new();

	public WebSocket(Stream stream)
	{
		_stream = stream;
	}

	/// <summary>The Sec-WebSocket-Accept value that answers a client’s Sec-WebSocket-Key.</summary>
	public static string AcceptKey(string clientKey)
	{
		using var sha1 = SHA1.Create();
		return Convert.ToBase64String(sha1.ComputeHash(Encoding.ASCII.GetBytes(clientKey.Trim() + AcceptGuid)));
	}

	/// <summary>Reads the next binary message: null once the client closes the connection. Pings are answered on the way.</summary>
	/// <exception cref="InvalidDataException">The client broke the protocol, or sent a message too large or not binary.</exception>
	/// <exception cref="IOException">The connection failed or timed out.</exception>
	public byte[]? Receive()
	{
		var message = new MemoryStream();
		var started = false;
		while (true)
		{
			var head = ReadExactly(2, allowEnd: !started);
			if (head is null)
				return null;
			var final = (head[0] & 0x80) != 0;
			var opcode = head[0] & 0x0F;
			if ((head[1] & 0x80) == 0)
				throw new InvalidDataException("A client’s frames must be masked.");
			long length = head[1] & 0x7F;
			if (length == 126)
			{
				var extended = ReadExactly(2)!;
				length = extended[0] << 8 | extended[1];
			}
			else if (length == 127)
			{
				var extended = ReadExactly(8)!;
				length = 0;
				foreach (var b in extended)
					length = length << 8 | b;
			}
			// Compared as room left, not as a sum: a length near the 64-bit limit would make the sum wrap round below the limit.
			if (length < 0 || length > MaxMessage - message.Length)
				throw new InvalidDataException("The message is too large.");
			var mask = ReadExactly(4)!;
			var payload = ReadExactly((int)length)!;
			for (var i = 0; i < payload.Length; i++)
				payload[i] ^= mask[i & 3];
			switch (opcode)
			{
				case Close:
					return null;
				case Ping:
					// Control frames may come between the frames of a message.
					SendFrame(Pong, payload);
					continue;
				case Pong:
					continue;
				case Binary when !started:
				case Continuation when started:
					started = true;
					message.Write(payload, 0, payload.Length);
					if (final)
						return message.ToArray();
					continue;
				default:
					throw new InvalidDataException("Only binary messages are expected.");
			}
		}
	}

	/// <summary>Sends one binary message. Safe to call from any thread.</summary>
	public void Send(byte[] message) => SendFrame(Binary, message);

	public void Dispose() => _stream.Dispose();

	/// <summary>Writes a frame in one piece, so that over TLS it goes as one record.</summary>
	private void SendFrame(int opcode, byte[] payload)
	{
		var headerLength = payload.Length < 126 ? 2 : payload.Length <= 0xFFFF ? 4 : 10;
		var frame = new byte[headerLength + payload.Length];
		frame[0] = (byte)(0x80 | opcode);
		if (headerLength == 2)
		{
			frame[1] = (byte)payload.Length;
		}
		else if (headerLength == 4)
		{
			frame[1] = 126;
			frame[2] = (byte)(payload.Length >> 8);
			frame[3] = (byte)payload.Length;
		}
		else
		{
			frame[1] = 127;
			for (var i = 0; i < 8; i++)
				frame[2 + i] = (byte)((long)payload.Length >> (56 - 8 * i));
		}
		Buffer.BlockCopy(payload, 0, frame, headerLength, payload.Length);
		lock (_writeLock)
		{
			_stream.Write(frame, 0, frame.Length);
			_stream.Flush();
		}
	}

	/// <summary>Reads exactly so many bytes; null when the stream ends before the first, if that is allowed.</summary>
	private byte[]? ReadExactly(int count, bool allowEnd = false)
	{
		var buffer = new byte[count];
		var read = 0;
		while (read < count)
		{
			var n = _stream.Read(buffer, read, count - read);
			if (n == 0)
			{
				if (read == 0 && allowEnd)
					return null;
				throw new EndOfStreamException("The connection ended in the middle of a frame.");
			}
			read += n;
		}
		return buffer;
	}
}
