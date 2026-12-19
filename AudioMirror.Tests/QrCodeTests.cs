using JocysCom.AudioMirror.Network;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;

namespace JocysCom.AudioMirror.Tests;

/// <summary>
/// Reads the QR Codes back with ZXing.Net, a reader independent of the encoder, from a picture of each symbol as a camera
/// would see it on the screen: black on white, 4 pixels a module, inside the quiet zone of 4 light modules that the standard
/// asks for.
/// </summary>
[TestClass]
public class QrCodeTests
{
	/// <summary>A link of the kind that the app shows, 76 characters.</summary>
	private const string Link = "https://192.168.1.20:8765/#c=Q3VZb2xkMmFtTWlycm9yAA&f=Q3VZb2xkMmFtTWlycm9yAA";

	/// <summary>A link of 91 characters.</summary>
	private const string LongLink = Link + "&n=Living-Room1";

	/// <summary>
	/// The reader reads the bytes as UTF-8: without an ECI segment a QR Code does not name its character set, and ZXing
	/// recognizes UTF-8 by its multi-byte sequences.
	/// </summary>
	[TestMethod]
	[DataRow("A")]
	[DataRow("HELLO WORLD")]
	[DataRow(Link)]
	[DataRow(LongLink)]
	[DataRow("Audio Mirror – Ąžuolas")]
	public void ReaderReadsTheText(string text)
	{
		Assert.AreEqual(text, Read(QrCode.Encode(text)));
	}

	/// <summary>
	/// In byte mode at level M, version 5 holds 84 bytes and version 6 holds 106 (ISO/IEC 18004, table 7): the link
	/// takes version 5, and a longer one version 6.
	/// </summary>
	[TestMethod]
	public void TakesTheSmallestVersionThatHoldsTheText()
	{
		Assert.AreEqual(76, Link.Length);
		Assert.AreEqual(91, LongLink.Length);
		Assert.AreEqual(17 + 4 * 6, QrCode.Encode(LongLink).GetLength(0));
		Assert.AreEqual(17 + 4 * 5, QrCode.Encode(Link).GetLength(0));
	}

	/// <summary>
	/// Version 40, the largest, holds 2331 bytes in byte mode at level M (ISO/IEC 18004, table 7). The reader reads it too,
	/// with its version information and its 49 interleaved blocks.
	/// </summary>
	[TestMethod]
	public void RejectsTextLongerThanVersion40Holds()
	{
		var longest = new string('a', 2331);
		var modules = QrCode.Encode(longest);
		Assert.AreEqual(17 + 4 * 40, modules.GetLength(0));
		Assert.AreEqual(longest, Read(modules));
		Assert.ThrowsExactly<ArgumentException>(() => QrCode.Encode(longest + "a"));
	}

	/// <summary>The picture the Devices tab shows reads back as drawn: its scale, its colours and its quiet zone.</summary>
	[TestMethod]
	public void ReaderReadsTheNetworkTabsPicture()
	{
		var link = $"http://192.168.1.20:8765/#c={ListenerKeys.ToBase64Url(ListenerKeys.RandomBytes(16))}&f={ListenerKeys.Fingerprint(new byte[32])}";
		var image = NetworkPanel.ToImage(link)!;
		var pixels = new byte[image.PixelWidth * image.PixelHeight];
		image.CopyPixels(pixels, image.PixelWidth, 0);
		var source = new RGBLuminanceSource(pixels, image.PixelWidth, image.PixelHeight, RGBLuminanceSource.BitmapFormat.Gray8);
		Assert.AreEqual(link, new QRCodeReader().decode(new BinaryBitmap(new HybridBinarizer(source)))?.Text);
	}

	/// <summary>
	/// The text that ZXing’s QR Code reader finds in a picture of the modules, black on white, 4 pixels a module, inside a
	/// quiet zone of 4 light modules; null when it finds none.
	/// </summary>
	private static string? Read(bool[,] modules)
	{
		const int quietZone = 4;
		const int scale = 4;
		var size = modules.GetLength(0);
		Assert.AreEqual(size, modules.GetLength(1), "The symbol is square.");
		var side = (size + quietZone * 2) * scale;
		var pixels = new byte[side * side];
		for (var y = 0; y < side; y++)
		{
			for (var x = 0; x < side; x++)
			{
				var row = y / scale - quietZone;
				var column = x / scale - quietZone;
				var dark = row >= 0 && row < size && column >= 0 && column < size && modules[row, column];
				pixels[y * side + x] = dark ? (byte)0 : (byte)255;
			}
		}
		var source = new RGBLuminanceSource(pixels, side, side, RGBLuminanceSource.BitmapFormat.Gray8);
		return new QRCodeReader().decode(new BinaryBitmap(new HybridBinarizer(source)))?.Text;
	}
}
