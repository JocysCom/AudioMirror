// Ported from TweetNaCl 20140427 (tweetnacl.c, https://tweetnacl.cr.yp.to/) and from its JavaScript port tweetnacl-js 1.0.3
// (nacl.js and nacl-fast.js, https://github.com/dchest/tweetnacl-js). TweetNaCl and tweetnacl-js are public domain.

namespace JocysCom.AudioMirror.Network;

/// <summary>
/// X25519 key agreement and XSalsa20-Poly1305 secret boxes, byte for byte the same as tweetnacl-js’s nacl.scalarMult and
/// nacl.secretbox, so that the PC and a browser can encrypt for each other.
/// </summary>
internal static class Nacl
{
	/// <summary>Length of a secret box key and of an X25519 scalar or point: a secret key, a public key or a shared secret.</summary>
	public const int KeyBytes = 32;

	/// <summary>Length of a secret box nonce. A key must never box two messages with the same nonce.</summary>
	public const int NonceBytes = 24;

	/// <summary>Length of the Poly1305 tag at the start of every secret box.</summary>
	public const int MacBytes = 16;

	#region X25519

	/// <summary>121665, the curve’s (A - 2) / 4, as a field element: 16 limbs of 16 bits, lowest first.</summary>
	private static readonly long[] A24 = { 0xDB41, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };

	/// <summary>
	/// X25519 (RFC 7748), as nacl.scalarMult and TweetNaCl’s crypto_scalarmult: multiplies the curve point whose u-coordinate
	/// is <paramref name="point"/> by <paramref name="scalar"/>, which it clamps first, and returns the product’s
	/// u-coordinate. A secret key times the other side’s public key is the secret both sides share.
	/// </summary>
	/// <exception cref="ArgumentException">The scalar or the point is not 32 bytes long.</exception>
	public static byte[] ScalarMult(byte[] scalar, byte[] point)
	{
		CheckLength(scalar, KeyBytes, nameof(scalar));
		CheckLength(point, KeyBytes, nameof(point));
		var z = new byte[32];
		Array.Copy(scalar, z, 31);
		z[31] = (byte)((scalar[31] & 127) | 64);
		z[0] &= 248;
		var x = new long[16];
		Unpack(x, point);
		var a = new long[16];
		var b = new long[16];
		var c = new long[16];
		var d = new long[16];
		var e = new long[16];
		var f = new long[16];
		var t = new long[31];
		Array.Copy(x, b, 16);
		a[0] = 1;
		d[0] = 1;
		// The Montgomery ladder, from the scalar’s bit 254 down. Its two points are kept as fractions: a / c and b / d.
		for (var i = 254; i >= 0; i--)
		{
			long bit = (z[i >> 3] >> (i & 7)) & 1;
			Swap(a, b, bit);
			Swap(c, d, bit);
			Add(e, a, c);
			Subtract(a, a, c);
			Add(c, b, d);
			Subtract(b, b, d);
			Multiply(d, e, e, t);
			Multiply(f, a, a, t);
			Multiply(a, c, a, t);
			Multiply(c, b, e, t);
			Add(e, a, c);
			Subtract(a, a, c);
			Multiply(b, a, a, t);
			Subtract(c, d, f);
			Multiply(a, c, A24, t);
			Add(a, a, d);
			Multiply(c, c, a, t);
			Multiply(a, d, f, t);
			Multiply(d, b, x, t);
			Multiply(b, e, e, t);
			Swap(a, b, bit);
			Swap(c, d, bit);
		}
		Invert(f, c, t);
		Multiply(a, a, f, t);
		var product = new byte[32];
		Pack(product, a);
		return product;
	}

	/// <summary>
	/// X25519 with the base point 9, as nacl.scalarMult.base: the public key of the secret key <paramref name="scalar"/>, the
	/// same one that nacl.box.keyPair.fromSecretKey gives.
	/// </summary>
	/// <exception cref="ArgumentException">The scalar is not 32 bytes long.</exception>
	public static byte[] ScalarMultBase(byte[] scalar)
	{
		var basePoint = new byte[KeyBytes];
		basePoint[0] = 9;
		return ScalarMult(scalar, basePoint);
	}

	/// <summary>Reads 32 little-endian bytes as a field element, without the top bit (TweetNaCl’s unpack25519).</summary>
	private static void Unpack(long[] o, byte[] n)
	{
		for (var i = 0; i < 16; i++)
			o[i] = n[2 * i] + ((long)n[2 * i + 1] << 8);
		o[15] &= 0x7fff;
	}

	/// <summary>Writes <paramref name="n"/>, fully reduced modulo 2^255 - 19, as 32 little-endian bytes (TweetNaCl’s pack25519).</summary>
	private static void Pack(byte[] o, long[] n)
	{
		var m = new long[16];
		var t = new long[16];
		Array.Copy(n, t, 16);
		Carry(t);
		Carry(t);
		Carry(t);
		// Subtracts the prime twice, each time keeping the result only when it is not below zero.
		for (var j = 0; j < 2; j++)
		{
			m[0] = t[0] - 0xffed;
			for (var i = 1; i < 15; i++)
			{
				m[i] = t[i] - 0xffff - ((m[i - 1] >> 16) & 1);
				m[i - 1] &= 0xffff;
			}
			m[15] = t[15] - 0x7fff - ((m[14] >> 16) & 1);
			var below = (m[15] >> 16) & 1;
			m[14] &= 0xffff;
			Swap(t, m, 1 - below);
		}
		for (var i = 0; i < 16; i++)
		{
			o[2 * i] = (byte)t[i];
			o[2 * i + 1] = (byte)(t[i] >> 8);
		}
	}

	/// <summary>
	/// Carries each limb’s bits above 16 into the next limb, and the top limb’s into the bottom one times 38, as 2^256 is 38
	/// modulo 2^255 - 19 (TweetNaCl’s car25519).
	/// </summary>
	private static void Carry(long[] o)
	{
		for (var i = 0; i < 16; i++)
		{
			o[i] += 1L << 16;
			var c = o[i] >> 16;
			if (i < 15)
				o[i + 1] += c - 1;
			else
				o[0] += 38 * (c - 1);
			o[i] -= c << 16;
		}
	}

	/// <summary>
	/// Swaps <paramref name="p"/> and <paramref name="q"/> when <paramref name="bit"/> is 1 and leaves them when it is 0, in
	/// the same time either way (TweetNaCl’s sel25519).
	/// </summary>
	private static void Swap(long[] p, long[] q, long bit)
	{
		var mask = ~(bit - 1);
		for (var i = 0; i < 16; i++)
		{
			var t = mask & (p[i] ^ q[i]);
			p[i] ^= t;
			q[i] ^= t;
		}
	}

	/// <summary>Sets <paramref name="o"/> to <paramref name="a"/> + <paramref name="b"/>, limb by limb (TweetNaCl’s A).</summary>
	private static void Add(long[] o, long[] a, long[] b)
	{
		for (var i = 0; i < 16; i++)
			o[i] = a[i] + b[i];
	}

	/// <summary>Sets <paramref name="o"/> to <paramref name="a"/> - <paramref name="b"/>, limb by limb (TweetNaCl’s Z).</summary>
	private static void Subtract(long[] o, long[] a, long[] b)
	{
		for (var i = 0; i < 16; i++)
			o[i] = a[i] - b[i];
	}

	/// <summary>
	/// Sets <paramref name="o"/>, which may be one of the inputs, to <paramref name="a"/> times <paramref name="b"/> modulo
	/// 2^255 - 19 (TweetNaCl’s M). <paramref name="t"/> is a work area of 31 limbs for the product.
	/// </summary>
	private static void Multiply(long[] o, long[] a, long[] b, long[] t)
	{
		Array.Clear(t, 0, 31);
		for (var i = 0; i < 16; i++)
			for (var j = 0; j < 16; j++)
				t[i + j] += a[i] * b[j];
		for (var i = 0; i < 15; i++)
			t[i] += 38 * t[i + 16];
		Array.Copy(t, o, 16);
		Carry(o);
		Carry(o);
	}

	/// <summary>
	/// Sets <paramref name="o"/> to the inverse of <paramref name="i"/>, i to the power p - 2 (TweetNaCl’s inv25519).
	/// <paramref name="o"/> and <paramref name="i"/> must be different arrays.
	/// </summary>
	private static void Invert(long[] o, long[] i, long[] t)
	{
		Array.Copy(i, o, 16);
		for (var a = 253; a >= 0; a--)
		{
			Multiply(o, o, o, t);
			if (a != 2 && a != 4)
				Multiply(o, o, i, t);
		}
	}

	#endregion

	#region Secret box

	/// <summary>"expand 32-byte k", the Salsa20 constant, as four little-endian words.</summary>
	private const uint Sigma0 = 0x61707865;
	private const uint Sigma1 = 0x3320646e;
	private const uint Sigma2 = 0x79622d32;
	private const uint Sigma3 = 0x6b206574;

	/// <summary>2^136 - p, with p = 2^130 - 5, in 17 limbs of 8 bits: adding it subtracts p modulo 2^136.</summary>
	private static readonly uint[] MinusP = { 5, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 252 };

	/// <summary>
	/// Encrypts and authenticates <paramref name="message"/> with XSalsa20-Poly1305, as nacl.secretbox: returns the 16-byte
	/// Poly1305 tag followed by the encrypted message, <see cref="MacBytes"/> bytes longer than the message.
	/// </summary>
	/// <param name="nonce">24 bytes that this key has not boxed a message with before.</param>
	/// <param name="key">The 32-byte secret key.</param>
	/// <exception cref="ArgumentException">The nonce or the key has the wrong length.</exception>
	public static byte[] SecretBox(byte[] message, byte[] nonce, byte[] key)
	{
		if (message is null)
			throw new ArgumentNullException(nameof(message));
		CheckLength(nonce, NonceBytes, nameof(nonce));
		CheckLength(key, KeyBytes, nameof(key));
		var block = new byte[64];
		var state = StartStream(nonce, key, block);
		var authKey = new byte[32];
		Array.Copy(block, authKey, 32);
		var box = new byte[MacBytes + message.Length];
		Xor(state, block, message, 0, box, MacBytes, message.Length);
		Poly1305(box, 0, box, MacBytes, message.Length, authKey);
		return box;
	}

	/// <summary>
	/// Checks and decrypts a box made by <see cref="SecretBox"/> or nacl.secretbox, as nacl.secretbox.open: returns the
	/// message, or null when the box is shorter than a tag or its tag does not match, so it was changed or made with another
	/// key or nonce. The tag is compared in the same time wherever it differs.
	/// </summary>
	/// <exception cref="ArgumentException">The nonce or the key has the wrong length.</exception>
	public static byte[]? SecretBoxOpen(byte[] box, byte[] nonce, byte[] key)
	{
		if (box is null)
			throw new ArgumentNullException(nameof(box));
		CheckLength(nonce, NonceBytes, nameof(nonce));
		CheckLength(key, KeyBytes, nameof(key));
		if (box.Length < MacBytes)
			return null;
		var block = new byte[64];
		var state = StartStream(nonce, key, block);
		var length = box.Length - MacBytes;
		var tag = new byte[MacBytes];
		Poly1305(tag, 0, box, MacBytes, length, block);
		if (!Verify16(tag, box))
			return null;
		var message = new byte[length];
		Xor(state, block, box, MacBytes, message, 0, length);
		return message;
	}

	/// <summary>
	/// Starts the XSalsa20 key stream of <paramref name="nonce"/> and <paramref name="key"/>: HSalsa20 makes a subkey from
	/// the key and the nonce’s first 16 bytes, and Salsa20 uses it with the nonce’s last 8 bytes and a block counter from 0.
	/// Returns the Salsa20 input words and writes the stream’s first 64 bytes into <paramref name="block"/>; the first 32 of
	/// them are the Poly1305 key.
	/// </summary>
	private static uint[] StartStream(byte[] nonce, byte[] key, byte[] block)
	{
		var state = new uint[16];
		state[0] = Sigma0;
		state[5] = Sigma1;
		state[10] = Sigma2;
		state[15] = Sigma3;
		for (var i = 0; i < 4; i++)
		{
			state[1 + i] = Load32(key, 4 * i);
			state[6 + i] = Load32(nonce, 4 * i);
			state[11 + i] = Load32(key, 16 + 4 * i);
		}
		// HSalsa20 is the Salsa20 core without the input added to the result: words 0, 5, 10, 15 and 6 to 9 are the subkey.
		Salsa20(state, block);
		for (var i = 0; i < 4; i++)
		{
			state[1 + i] = Load32(block, 20 * i) - state[5 * i];
			state[11 + i] = Load32(block, 24 + 4 * i) - state[6 + i];
		}
		state[6] = Load32(nonce, 16);
		state[7] = Load32(nonce, 20);
		state[8] = 0;
		state[9] = 0;
		Salsa20(state, block);
		return state;
	}

	/// <summary>
	/// XORs <paramref name="count"/> bytes of <paramref name="source"/> from <paramref name="sourceOffset"/> into
	/// <paramref name="target"/> from <paramref name="targetOffset"/> with the key stream from its byte 32 on, the bytes after
	/// the Poly1305 key. <paramref name="block"/> holds the stream’s first block; the next blocks are made into it as needed.
	/// </summary>
	private static void Xor(uint[] state, byte[] block, byte[] source, int sourceOffset, byte[] target, int targetOffset, int count)
	{
		var used = 32;
		for (var i = 0; i < count; i++)
		{
			if (used == 64)
			{
				// The 64-bit block counter, in words 8 and 9.
				if (++state[8] == 0)
					state[9]++;
				Salsa20(state, block);
				used = 0;
			}
			target[targetOffset + i] = (byte)(source[sourceOffset + i] ^ block[used++]);
		}
	}

	/// <summary>
	/// The Salsa20 core (nacl-fast.js’s core_salsa20): 20 rounds over the 16 words of <paramref name="input"/>, then the
	/// input added to the result, written as 64 little-endian bytes into <paramref name="output"/>.
	/// </summary>
	private static void Salsa20(uint[] input, byte[] output)
	{
		uint x0 = input[0], x1 = input[1], x2 = input[2], x3 = input[3], x4 = input[4], x5 = input[5], x6 = input[6],
			x7 = input[7], x8 = input[8], x9 = input[9], x10 = input[10], x11 = input[11], x12 = input[12], x13 = input[13],
			x14 = input[14], x15 = input[15];
		for (var i = 0; i < 20; i += 2)
		{
			// Column round.
			x4 ^= Rotate(x0 + x12, 7);
			x8 ^= Rotate(x4 + x0, 9);
			x12 ^= Rotate(x8 + x4, 13);
			x0 ^= Rotate(x12 + x8, 18);
			x9 ^= Rotate(x5 + x1, 7);
			x13 ^= Rotate(x9 + x5, 9);
			x1 ^= Rotate(x13 + x9, 13);
			x5 ^= Rotate(x1 + x13, 18);
			x14 ^= Rotate(x10 + x6, 7);
			x2 ^= Rotate(x14 + x10, 9);
			x6 ^= Rotate(x2 + x14, 13);
			x10 ^= Rotate(x6 + x2, 18);
			x3 ^= Rotate(x15 + x11, 7);
			x7 ^= Rotate(x3 + x15, 9);
			x11 ^= Rotate(x7 + x3, 13);
			x15 ^= Rotate(x11 + x7, 18);
			// Row round.
			x1 ^= Rotate(x0 + x3, 7);
			x2 ^= Rotate(x1 + x0, 9);
			x3 ^= Rotate(x2 + x1, 13);
			x0 ^= Rotate(x3 + x2, 18);
			x6 ^= Rotate(x5 + x4, 7);
			x7 ^= Rotate(x6 + x5, 9);
			x4 ^= Rotate(x7 + x6, 13);
			x5 ^= Rotate(x4 + x7, 18);
			x11 ^= Rotate(x10 + x9, 7);
			x8 ^= Rotate(x11 + x10, 9);
			x9 ^= Rotate(x8 + x11, 13);
			x10 ^= Rotate(x9 + x8, 18);
			x12 ^= Rotate(x15 + x14, 7);
			x13 ^= Rotate(x12 + x15, 9);
			x14 ^= Rotate(x13 + x12, 13);
			x15 ^= Rotate(x14 + x13, 18);
		}
		Store32(output, 0, x0 + input[0]);
		Store32(output, 4, x1 + input[1]);
		Store32(output, 8, x2 + input[2]);
		Store32(output, 12, x3 + input[3]);
		Store32(output, 16, x4 + input[4]);
		Store32(output, 20, x5 + input[5]);
		Store32(output, 24, x6 + input[6]);
		Store32(output, 28, x7 + input[7]);
		Store32(output, 32, x8 + input[8]);
		Store32(output, 36, x9 + input[9]);
		Store32(output, 40, x10 + input[10]);
		Store32(output, 44, x11 + input[11]);
		Store32(output, 48, x12 + input[12]);
		Store32(output, 52, x13 + input[13]);
		Store32(output, 56, x14 + input[14]);
		Store32(output, 60, x15 + input[15]);
	}

	/// <summary>
	/// Poly1305, as TweetNaCl’s crypto_onetimeauth: writes the 16-byte tag of <paramref name="count"/> bytes of
	/// <paramref name="message"/> from <paramref name="offset"/> into <paramref name="tag"/> from <paramref name="tagOffset"/>,
	/// under the one-time key in the first 32 bytes of <paramref name="key"/>. Numbers are kept in 17 limbs of 8 bits.
	/// </summary>
	private static void Poly1305(byte[] tag, int tagOffset, byte[] message, int offset, int count, byte[] key)
	{
		var r = new uint[17];
		var h = new uint[17];
		var c = new uint[17];
		var x = new uint[17];
		for (var j = 0; j < 16; j++)
			r[j] = key[j];
		r[3] &= 15;
		r[4] &= 252;
		r[7] &= 15;
		r[8] &= 252;
		r[11] &= 15;
		r[12] &= 252;
		r[15] &= 15;
		while (count > 0)
		{
			// Adds the next 16 bytes, or fewer at the end, with a 1 after them.
			var n = Math.Min(16, count);
			Array.Clear(c, 0, 17);
			for (var j = 0; j < n; j++)
				c[j] = message[offset + j];
			c[n] = 1;
			offset += n;
			count -= n;
			Add1305(h, c);
			// Multiplies by r. 2^136 is 320 modulo p, so the product’s limbs from 17 up come back to the bottom times 320.
			for (var i = 0; i < 17; i++)
			{
				x[i] = 0;
				for (var j = 0; j < 17; j++)
					x[i] += h[j] * (j <= i ? r[i - j] : 320 * r[i + 17 - j]);
			}
			Array.Copy(x, h, 17);
			// Carries the limbs back to 8 bits; the bits from 2^130 up come back to the bottom times 5.
			uint u = 0;
			for (var j = 0; j < 16; j++)
			{
				u += h[j];
				h[j] = u & 255;
				u >>= 8;
			}
			u += h[16];
			h[16] = u & 3;
			u = 5 * (u >> 2);
			for (var j = 0; j < 16; j++)
			{
				u += h[j];
				h[j] = u & 255;
				u >>= 8;
			}
			u += h[16];
			h[16] = u;
		}
		// Subtracts p when h is not below it, without a branch: adding -p sets the top bit only when h is below p.
		var g = (uint[])h.Clone();
		Add1305(h, MinusP);
		var keep = 0u - (h[16] >> 7);
		for (var j = 0; j < 17; j++)
			h[j] ^= keep & (g[j] ^ h[j]);
		// Adds the key’s second half, modulo 2^128.
		for (var j = 0; j < 16; j++)
			c[j] = key[16 + j];
		c[16] = 0;
		Add1305(h, c);
		for (var j = 0; j < 16; j++)
			tag[tagOffset + j] = (byte)h[j];
	}

	/// <summary>Adds <paramref name="c"/> to <paramref name="h"/>, both 17 limbs of 8 bits, with carries (TweetNaCl’s add1305).</summary>
	private static void Add1305(uint[] h, uint[] c)
	{
		uint u = 0;
		for (var j = 0; j < 17; j++)
		{
			u += h[j] + c[j];
			h[j] = u & 255;
			u >>= 8;
		}
	}

	/// <summary>
	/// Whether the first 16 bytes of <paramref name="x"/> and <paramref name="y"/> are the same, found in the same time
	/// wherever they differ (TweetNaCl’s crypto_verify_16).
	/// </summary>
	private static bool Verify16(byte[] x, byte[] y)
	{
		uint d = 0;
		for (var i = 0; i < 16; i++)
			d |= (uint)(x[i] ^ y[i]);
		return (1 & ((d - 1) >> 8)) == 1;
	}

	/// <summary>Reads 4 bytes of <paramref name="x"/> from <paramref name="i"/> as a little-endian word.</summary>
	private static uint Load32(byte[] x, int i) =>
		x[i] | (uint)x[i + 1] << 8 | (uint)x[i + 2] << 16 | (uint)x[i + 3] << 24;

	/// <summary>Writes <paramref name="u"/> into 4 bytes of <paramref name="x"/> from <paramref name="i"/>, little-endian.</summary>
	private static void Store32(byte[] x, int i, uint u)
	{
		x[i] = (byte)u;
		x[i + 1] = (byte)(u >> 8);
		x[i + 2] = (byte)(u >> 16);
		x[i + 3] = (byte)(u >> 24);
	}

	/// <summary>Rotates the bits of <paramref name="u"/> left by <paramref name="c"/>.</summary>
	private static uint Rotate(uint u, int c) => u << c | u >> (32 - c);

	#endregion

	/// <summary>Throws when <paramref name="value"/> is null or not <paramref name="length"/> bytes long.</summary>
	private static void CheckLength(byte[] value, int length, string name)
	{
		if (value is null)
			throw new ArgumentNullException(name);
		if (value.Length != length)
			throw new ArgumentException($"It must be {length} bytes long, not {value.Length}.", name);
	}
}
