/*
 * QR Code generator library: a C# port of the Java version of Project Nayuki's library,
 * https://github.com/nayuki/QR-Code-generator at commit 9a217d443937f60cc56c1458c39a211d7f2d3af5,
 * reduced to text in byte mode at error correction level M.
 *
 * Copyright (c) Project Nayuki. (MIT License)
 * https://www.nayuki.io/page/qr-code-generator-library
 *
 * Permission is hereby granted, free of charge, to any person obtaining a copy of
 * this software and associated documentation files (the "Software"), to deal in
 * the Software without restriction, including without limitation the rights to
 * use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of
 * the Software, and to permit persons to whom the Software is furnished to do so,
 * subject to the following conditions:
 * - The above copyright notice and this permission notice shall be included in
 *   all copies or substantial portions of the Software.
 * - The Software is provided "as is", without warranty of any kind, express or
 *   implied, including but not limited to the warranties of merchantability,
 *   fitness for a particular purpose and noninfringement. In no event shall the
 *   authors or copyright holders be liable for any claim, damages or other
 *   liability, whether in an action of contract, tort or otherwise, arising from,
 *   out of or in connection with the Software or the use or other dealings in the
 *   Software.
 */

using System.Text;

namespace JocysCom.AudioMirror.Network;

/// <summary>
/// Makes QR Codes (Model 2, ISO/IEC 18004) of text for cameras to scan: the text’s UTF-8 bytes in one byte mode segment,
/// at error correction level M, which a reader can still read with about 15% of its codewords wrong.
/// </summary>
internal static class QrCode
{
	/// <summary>
	/// The QR Code of the text, as its modules indexed [row, column], true for dark, without the quiet zone: the text’s UTF-8
	/// bytes in byte mode at level M, in the smallest version, 1 to 40, that holds them, so 17 + 4 * version modules a side,
	/// with the mask that the standard’s penalty rules score lowest.
	/// </summary>
	/// <exception cref="ArgumentNullException">The text is null.</exception>
	/// <exception cref="ArgumentException">The text takes more than 2331 bytes in UTF-8, all that version 40 holds.</exception>
	public static bool[,] Encode(string text)
	{
		if (text is null)
			throw new ArgumentNullException(nameof(text));
		var data = Encoding.UTF8.GetBytes(text);

		// Find the minimal version number to use
		int version, dataCapacityBits;
		for (version = MinVersion; ; version++)
		{
			dataCapacityBits = GetNumDataCodewords(version) * 8;  // Number of data bits available
			var dataUsedBits = GetTotalBits(data.Length, version);
			if (dataUsedBits != -1 && dataUsedBits <= dataCapacityBits)
				break;  // This version number is found to be suitable
			if (version >= MaxVersion)  // All versions in the range could not fit the given data
				throw new ArgumentException(
					$"The text takes {data.Length} bytes in UTF-8, more than a QR Code holds at error correction level M.",
					nameof(text));
		}

		// Concatenate the segment’s mode indicator, byte count and bytes to create the data bit string
		var bb = new List<bool>();
		AppendBits(bb, ByteModeIndicator, 4);
		AppendBits(bb, data.Length, NumCharCountBits(version));
		foreach (var b in data)
			AppendBits(bb, b, 8);

		// Add terminator and pad up to a byte if applicable
		AppendBits(bb, 0, Math.Min(4, dataCapacityBits - bb.Count));
		AppendBits(bb, 0, (8 - bb.Count % 8) % 8);

		// Pad with alternating bytes until data capacity is reached
		for (var padByte = 0xEC; bb.Count < dataCapacityBits; padByte ^= 0xEC ^ 0x11)
			AppendBits(bb, padByte, 8);

		// Pack bits into bytes in big endian
		var dataCodewords = new byte[bb.Count / 8];
		for (var i = 0; i < bb.Count; i++)
		{
			if (bb[i])
				dataCodewords[i >> 3] |= (byte)(1 << (7 - (i & 7)));
		}
		return new Symbol(version, dataCodewords).Modules;
	}

	/// <summary>A QR Code symbol while it is drawn: its modules, and which of them are function modules.</summary>
	private sealed class Symbol
	{
		/// <summary>The version, 1 to 40.</summary>
		private readonly int _version;

		/// <summary>The width and height in modules: version * 4 + 17, 21 to 177.</summary>
		private readonly int _size;

		/// <summary>The function modules, indexed [row, column], which masks leave unchanged.</summary>
		private readonly bool[,] _isFunction;

		/// <summary>Draws the symbol of the version with the data codewords and the mask of the lowest penalty.</summary>
		public Symbol(int version, byte[] dataCodewords)
		{
			_version = version;
			_size = version * 4 + 17;
			Modules = new bool[_size, _size];  // Initially all light
			_isFunction = new bool[_size, _size];

			// Compute ECC, draw modules
			DrawFunctionPatterns();
			var allCodewords = AddEccAndInterleave(dataCodewords);
			DrawCodewords(allCodewords);

			// Automatically choose best mask
			var mask = 0;
			var minPenalty = int.MaxValue;
			for (var i = 0; i < 8; i++)
			{
				ApplyMask(i);
				DrawFormatBits(i);
				var penalty = GetPenaltyScore();
				if (penalty < minPenalty)
				{
					mask = i;
					minPenalty = penalty;
				}
				ApplyMask(i);  // Undoes the mask due to XOR
			}
			ApplyMask(mask);  // Apply the final choice of mask
			DrawFormatBits(mask);  // Overwrite old format bits
		}

		/// <summary>The modules, indexed [row, column]: false for light, true for dark.</summary>
		public bool[,] Modules { get; }

		/// <summary>Draws and marks all function modules of the version.</summary>
		private void DrawFunctionPatterns()
		{
			// Draw horizontal and vertical timing patterns
			for (var i = 0; i < _size; i++)
			{
				SetFunctionModule(6, i, i % 2 == 0);
				SetFunctionModule(i, 6, i % 2 == 0);
			}

			// Draw 3 finder patterns (all corners except bottom right; overwrites some timing modules)
			DrawFinderPattern(3, 3);
			DrawFinderPattern(_size - 4, 3);
			DrawFinderPattern(3, _size - 4);

			// Draw numerous alignment patterns
			var alignPatPos = GetAlignmentPatternPositions();
			var numAlign = alignPatPos.Length;
			for (var i = 0; i < numAlign; i++)
			{
				for (var j = 0; j < numAlign; j++)
				{
					// Don’t draw on the three finder corners
					if (!(i == 0 && j == 0 || i == 0 && j == numAlign - 1 || i == numAlign - 1 && j == 0))
						DrawAlignmentPattern(alignPatPos[i], alignPatPos[j]);
				}
			}

			// Draw configuration data
			DrawFormatBits(0);  // Dummy mask value; overwritten later in the constructor
			DrawVersion();
		}

		/// <summary>Draws both copies of the format bits, with their error correction code, for level M and the mask.</summary>
		private void DrawFormatBits(int mask)
		{
			// Calculate error correction code and pack bits
			var data = EccFormatBits << 3 | mask;  // errCorrLvl is uint2, mask is uint3
			var rem = data;
			for (var i = 0; i < 10; i++)
				rem = (rem << 1) ^ ((rem >> 9) * 0x537);
			var bits = (data << 10 | rem) ^ 0x5412;  // uint15

			// Draw first copy
			for (var i = 0; i <= 5; i++)
				SetFunctionModule(8, i, GetBit(bits, i));
			SetFunctionModule(8, 7, GetBit(bits, 6));
			SetFunctionModule(8, 8, GetBit(bits, 7));
			SetFunctionModule(7, 8, GetBit(bits, 8));
			for (var i = 9; i < 15; i++)
				SetFunctionModule(14 - i, 8, GetBit(bits, i));

			// Draw second copy
			for (var i = 0; i < 8; i++)
				SetFunctionModule(_size - 1 - i, 8, GetBit(bits, i));
			for (var i = 8; i < 15; i++)
				SetFunctionModule(8, _size - 15 + i, GetBit(bits, i));
			SetFunctionModule(8, _size - 8, true);  // Always dark
		}

		/// <summary>Draws both copies of the version bits, with their error correction code, in versions 7 to 40.</summary>
		private void DrawVersion()
		{
			if (_version < 7)
				return;

			// Calculate error correction code and pack bits
			var rem = _version;  // version is uint6, in the range [7, 40]
			for (var i = 0; i < 12; i++)
				rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
			var bits = _version << 12 | rem;  // uint18

			// Draw two copies
			for (var i = 0; i < 18; i++)
			{
				var bit = GetBit(bits, i);
				var a = _size - 11 + i % 3;
				var b = i / 3;
				SetFunctionModule(a, b, bit);
				SetFunctionModule(b, a, bit);
			}
		}

		/// <summary>Draws a 9 * 9 finder pattern with its separator, centered at (x, y), skipping modules off the symbol.</summary>
		private void DrawFinderPattern(int x, int y)
		{
			for (var dy = -4; dy <= 4; dy++)
			{
				for (var dx = -4; dx <= 4; dx++)
				{
					var dist = Math.Max(Math.Abs(dx), Math.Abs(dy));  // Chebyshev/infinity norm
					int xx = x + dx, yy = y + dy;
					if (0 <= xx && xx < _size && 0 <= yy && yy < _size)
						SetFunctionModule(xx, yy, dist != 2 && dist != 4);
				}
			}
		}

		/// <summary>Draws a 5 * 5 alignment pattern centered at (x, y), which must be in bounds.</summary>
		private void DrawAlignmentPattern(int x, int y)
		{
			for (var dy = -2; dy <= 2; dy++)
			{
				for (var dx = -2; dx <= 2; dx++)
					SetFunctionModule(x + dx, y + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
			}
		}

		/// <summary>Sets the color of the module at column x, row y, and marks it as a function module.</summary>
		private void SetFunctionModule(int x, int y, bool isDark)
		{
			Modules[y, x] = isDark;
			_isFunction[y, x] = true;
		}

		/// <summary>
		/// The data codewords split into blocks, each followed by its Reed-Solomon error correction codewords at level M, with
		/// the bytes of the blocks interleaved.
		/// </summary>
		private byte[] AddEccAndInterleave(byte[] data)
		{
			// Calculate parameter numbers
			var numBlocks = NumErrorCorrectionBlocks[_version];
			var blockEccLen = EccCodewordsPerBlock[_version];
			var rawCodewords = GetNumRawDataModules(_version) / 8;
			var numShortBlocks = numBlocks - rawCodewords % numBlocks;
			var shortBlockLen = rawCodewords / numBlocks;

			// Split data into blocks and append ECC to each block
			var blocks = new byte[numBlocks][];
			var rsDiv = ReedSolomonComputeDivisor(blockEccLen);
			for (int i = 0, k = 0; i < numBlocks; i++)
			{
				var dat = new byte[shortBlockLen - blockEccLen + (i < numShortBlocks ? 0 : 1)];
				Array.Copy(data, k, dat, 0, dat.Length);
				k += dat.Length;
				var block = new byte[shortBlockLen + 1];
				Array.Copy(dat, block, dat.Length);
				var ecc = ReedSolomonComputeRemainder(dat, rsDiv);
				Array.Copy(ecc, 0, block, block.Length - blockEccLen, ecc.Length);
				blocks[i] = block;
			}

			// Interleave (not concatenate) the bytes from every block into a single sequence
			var result = new byte[rawCodewords];
			for (int i = 0, k = 0; i < blocks[0].Length; i++)
			{
				for (var j = 0; j < blocks.Length; j++)
				{
					// Skip the padding byte in short blocks
					if (i != shortBlockLen - blockEccLen || j >= numShortBlocks)
					{
						result[k] = blocks[j][i];
						k++;
					}
				}
			}
			return result;
		}

		/// <summary>Draws the data and error correction codewords on the modules that are not function modules.</summary>
		private void DrawCodewords(byte[] data)
		{
			var i = 0;  // Bit index into the data
			// Do the funny zigzag scan
			for (var right = _size - 1; right >= 1; right -= 2)  // Index of right column in each column pair
			{
				if (right == 6)
					right = 5;
				for (var vert = 0; vert < _size; vert++)  // Vertical counter
				{
					for (var j = 0; j < 2; j++)
					{
						var x = right - j;  // Actual x coordinate
						var upward = ((right + 1) & 2) == 0;
						var y = upward ? _size - 1 - vert : vert;  // Actual y coordinate
						if (!_isFunction[y, x] && i < data.Length * 8)
						{
							Modules[y, x] = GetBit(data[i >> 3], 7 - (i & 7));
							i++;
						}
						// Any remainder bits (0 to 7) were made light by the constructor and are left unchanged here
					}
				}
			}
		}

		/// <summary>
		/// XORs the codeword modules with the mask pattern, 0 to 7. Applying the same mask again undoes it; a finished symbol
		/// has exactly one mask applied.
		/// </summary>
		private void ApplyMask(int mask)
		{
			for (var y = 0; y < _size; y++)
			{
				for (var x = 0; x < _size; x++)
				{
					var invert = mask switch
					{
						0 => (x + y) % 2 == 0,
						1 => y % 2 == 0,
						2 => x % 3 == 0,
						3 => (x + y) % 3 == 0,
						4 => (x / 3 + y / 2) % 2 == 0,
						5 => x * y % 2 + x * y % 3 == 0,
						6 => (x * y % 2 + x * y % 3) % 2 == 0,
						7 => ((x + y) % 2 + x * y % 3) % 2 == 0,
						_ => throw new ArgumentOutOfRangeException(nameof(mask)),
					};
					Modules[y, x] ^= invert & !_isFunction[y, x];
				}
			}
		}

		/// <summary>
		/// The penalty score of the modules as they are: runs of one color in rows and columns, finder-like patterns, 2 * 2
		/// blocks of one color, and the imbalance of dark and light modules.
		/// </summary>
		private int GetPenaltyScore()
		{
			var result = 0;

			// Adjacent modules in row having same color, and finder-like patterns
			for (var y = 0; y < _size; y++)
			{
				var runColor = false;
				var runX = 0;
				var runHistory = new int[7];
				for (var x = 0; x < _size; x++)
				{
					if (Modules[y, x] == runColor)
					{
						runX++;
						if (runX == 5)
							result += PenaltyN1;
						else if (runX > 5)
							result++;
					}
					else
					{
						FinderPenaltyAddHistory(runX, runHistory);
						if (!runColor)
							result += FinderPenaltyCountPatterns(runHistory) * PenaltyN3;
						runColor = Modules[y, x];
						runX = 1;
					}
				}
				result += FinderPenaltyTerminateAndCount(runColor, runX, runHistory) * PenaltyN3;
			}
			// Adjacent modules in column having same color, and finder-like patterns
			for (var x = 0; x < _size; x++)
			{
				var runColor = false;
				var runY = 0;
				var runHistory = new int[7];
				for (var y = 0; y < _size; y++)
				{
					if (Modules[y, x] == runColor)
					{
						runY++;
						if (runY == 5)
							result += PenaltyN1;
						else if (runY > 5)
							result++;
					}
					else
					{
						FinderPenaltyAddHistory(runY, runHistory);
						if (!runColor)
							result += FinderPenaltyCountPatterns(runHistory) * PenaltyN3;
						runColor = Modules[y, x];
						runY = 1;
					}
				}
				result += FinderPenaltyTerminateAndCount(runColor, runY, runHistory) * PenaltyN3;
			}

			// 2*2 blocks of modules having same color
			for (var y = 0; y < _size - 1; y++)
			{
				for (var x = 0; x < _size - 1; x++)
				{
					var color = Modules[y, x];
					if (color == Modules[y, x + 1] &&
						color == Modules[y + 1, x] &&
						color == Modules[y + 1, x + 1])
						result += PenaltyN2;
				}
			}

			// Balance of dark and light modules
			var dark = 0;
			foreach (var color in Modules)
			{
				if (color)
					dark++;
			}
			var total = _size * _size;  // Note that size is odd, so dark/total != 1/2
			// Compute the smallest integer k >= 0 such that (45-5k)% <= dark/total <= (55+5k)%
			var k = (Math.Abs(dark * 20 - total * 10) + total - 1) / total - 1;
			result += k * PenaltyN4;
			return result;
		}

		/// <summary>The ascending positions, 0 to 176, of the version’s alignment patterns, the same on both axes.</summary>
		private int[] GetAlignmentPatternPositions()
		{
			if (_version == 1)
				return [];
			var numAlign = _version / 7 + 2;
			var step = (_version * 8 + numAlign * 3 + 5) / (numAlign * 4 - 4) * 2;
			var result = new int[numAlign];
			result[0] = 6;
			for (int i = result.Length - 1, pos = _size - 7; i >= 1; i--, pos -= step)
				result[i] = pos;
			return result;
		}

		/// <summary>
		/// Pushes the run length to the front of the history and drops the last; a line’s first run gets the light border
		/// added.
		/// </summary>
		private void FinderPenaltyAddHistory(int currentRunLength, int[] runHistory)
		{
			if (runHistory[0] == 0)
				currentRunLength += _size;  // Add light border to initial run
			Array.Copy(runHistory, 0, runHistory, 1, runHistory.Length - 1);
			runHistory[0] = currentRunLength;
		}

		/// <summary>Ends a row or column of modules and returns the finder-like patterns, 0 to 2, of its last runs.</summary>
		private int FinderPenaltyTerminateAndCount(bool currentRunColor, int currentRunLength, int[] runHistory)
		{
			if (currentRunColor)  // Terminate dark run
			{
				FinderPenaltyAddHistory(currentRunLength, runHistory);
				currentRunLength = 0;
			}
			currentRunLength += _size;  // Add light border to final run
			FinderPenaltyAddHistory(currentRunLength, runHistory);
			return FinderPenaltyCountPatterns(runHistory);
		}

		/// <summary>
		/// The finder-like patterns, 0 to 2, at the end of the run history: dark, light, dark, light and dark runs in the ratio
		/// 1:1:3:1:1, counted for each side with a light run of 4 units or more. Only valid right after a light run is added.
		/// </summary>
		private static int FinderPenaltyCountPatterns(int[] runHistory)
		{
			var n = runHistory[1];
			var core = n > 0 && runHistory[2] == n && runHistory[3] == n * 3 && runHistory[4] == n && runHistory[5] == n;
			return (core && runHistory[0] >= n * 4 && runHistory[6] >= n ? 1 : 0)
				+ (core && runHistory[6] >= n * 4 && runHistory[0] >= n ? 1 : 0);
		}
	}

	/// <summary>
	/// The bits that a byte mode segment of the bytes takes in the version: mode indicator, byte count and bytes; -1 when the
	/// count does not fit its field.
	/// </summary>
	private static int GetTotalBits(int numBytes, int version)
	{
		var ccbits = NumCharCountBits(version);
		if (numBytes >= 1 << ccbits)
			return -1;  // The segment’s length doesn’t fit the field’s bit width
		return 4 + ccbits + numBytes * 8;
	}

	/// <summary>The bit width of a byte mode segment’s byte count: 8 in versions 1 to 9, 16 in versions 10 to 40.</summary>
	private static int NumCharCountBits(int version) => version < 10 ? 8 : 16;

	/// <summary>
	/// The data bits that the version holds once all function modules are excluded, 208 to 29648, remainder bits included, so
	/// not always a multiple of 8.
	/// </summary>
	private static int GetNumRawDataModules(int ver)
	{
		var size = ver * 4 + 17;
		var result = size * size;   // Number of modules in the whole QR Code square
		result -= 8 * 8 * 3;        // Subtract the three finders with separators
		result -= 15 * 2 + 1;       // Subtract the format information and dark module
		result -= (size - 16) * 2;  // Subtract the timing patterns (excluding finders)
		if (ver >= 2)
		{
			var numAlign = ver / 7 + 2;
			result -= (numAlign - 1) * (numAlign - 1) * 25;  // Subtract alignment patterns not overlapping with timing patterns
			result -= (numAlign - 2) * 2 * 20;  // Subtract alignment patterns that overlap with timing patterns
			if (ver >= 7)
				result -= 6 * 3 * 2;  // Subtract version information
		}
		return result;
	}

	/// <summary>The 8-bit data codewords, error correction excluded, that the version holds at level M.</summary>
	private static int GetNumDataCodewords(int ver)
		=> GetNumRawDataModules(ver) / 8 - EccCodewordsPerBlock[ver] * NumErrorCorrectionBlocks[ver];

	/// <summary>
	/// The Reed-Solomon generator polynomial of the degree: (x - r^0) * (x - r^1) * ... * (x - r^(degree-1)) in GF(2^8/0x11D),
	/// r = 0x02, with the coefficients from the highest power to the lowest and without the leading 1: x^3 + 255x^2 + 8x + 93
	/// is {255, 8, 93}.
	/// </summary>
	private static byte[] ReedSolomonComputeDivisor(int degree)
	{
		var result = new byte[degree];
		result[degree - 1] = 1;  // Start off with the monomial x^0

		var root = 1;
		for (var i = 0; i < degree; i++)
		{
			// Multiply the current product by (x - r^i)
			for (var j = 0; j < result.Length; j++)
			{
				result[j] = (byte)ReedSolomonMultiply(result[j], root);
				if (j + 1 < result.Length)
					result[j] ^= result[j + 1];
			}
			root = ReedSolomonMultiply(root, 0x02);
		}
		return result;
	}

	/// <summary>The Reed-Solomon error correction codewords of the data: the remainder of dividing it by the divisor.</summary>
	private static byte[] ReedSolomonComputeRemainder(byte[] data, byte[] divisor)
	{
		var result = new byte[divisor.Length];
		foreach (var b in data)  // Polynomial division
		{
			var factor = b ^ result[0];
			Array.Copy(result, 1, result, 0, result.Length - 1);
			result[result.Length - 1] = 0;
			for (var i = 0; i < result.Length; i++)
				result[i] ^= (byte)ReedSolomonMultiply(divisor[i], factor);
		}
		return result;
	}

	/// <summary>The product of two field elements, unsigned 8-bit integers, modulo GF(2^8/0x11D).</summary>
	private static int ReedSolomonMultiply(int x, int y)
	{
		// Russian peasant multiplication
		var z = 0;
		for (var i = 7; i >= 0; i--)
		{
			z = (z << 1) ^ ((z >> 7) * 0x11D);
			z ^= ((y >> i) & 1) * x;
		}
		return z;
	}

	/// <summary>Appends the low len bits of the value to the bit string, the highest first.</summary>
	private static void AppendBits(List<bool> bb, int val, int len)
	{
		for (var i = len - 1; i >= 0; i--)  // Append bit by bit
			bb.Add(GetBit(val, i));
	}

	/// <summary>True when bit i of x is 1.</summary>
	private static bool GetBit(int x, int i) => ((x >> i) & 1) != 0;

	/// <summary>The smallest version of the QR Code Model 2 standard.</summary>
	private const int MinVersion = 1;

	/// <summary>The largest version of the QR Code Model 2 standard.</summary>
	private const int MaxVersion = 40;

	/// <summary>The mode indicator of a byte mode segment.</summary>
	private const int ByteModeIndicator = 0x4;

	/// <summary>The two bits of error correction level M in the format information.</summary>
	private const int EccFormatBits = 0;

	// For use in GetPenaltyScore(), when evaluating which mask is best.
	private const int PenaltyN1 = 3;
	private const int PenaltyN2 = 3;
	private const int PenaltyN3 = 40;
	private const int PenaltyN4 = 10;

	/// <summary>The error correction codewords in each block at level M, by version; index 0 is padding.</summary>
	private static readonly int[] EccCodewordsPerBlock =
	{
		//0,  1,  2,  3,  4,  5,  6,  7,  8,  9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40
		-1, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28,
	};

	/// <summary>The error correction blocks at level M, by version; index 0 is padding.</summary>
	private static readonly int[] NumErrorCorrectionBlocks =
	{
		//0, 1, 2, 3, 4, 5, 6, 7, 8, 9,10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40
		-1, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5,  5,  8,  9,  9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49,
	};
}
