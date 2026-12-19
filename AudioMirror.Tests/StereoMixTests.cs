using JocysCom.AudioMirror.Audio;
using static JocysCom.AudioMirror.Audio.CoreAudio;

namespace JocysCom.AudioMirror.Tests;

/// <summary>How the source’s channels are mixed into the stereo that listeners get.</summary>
[TestClass]
public class StereoMixTests
{
	[TestMethod]
	public void LeavesMonoAndStereoAsTheyAre()
	{
		CollectionAssert.AreEqual(new[] { (1f, 1f) }, StereoMix.For(Format(1, 0x4)), "One channel, on both sides.");
		CollectionAssert.AreEqual(new[] { (1f, 0f), (0f, 1f) }, StereoMix.For(Format(2, 0x3)));
		CollectionAssert.AreEqual(new[] { (1f, 0f), (0f, 1f) },
			StereoMix.For(new WaveFormatExtensible { FormatTag = WAVE_FORMAT_IEEE_FLOAT, Channels = 2 }), "The older kind of format.");
	}

	/// <summary>What Windows’ own converter was measured to make of each channel.</summary>
	[TestMethod]
	[DataRow(6, 0x3Fu, "0.314/0 0/0.314 0.222/0.222 0.031/0.031 0.268/0.164 0.164/0.268", DisplayName = "5.1 with back speakers")]
	[DataRow(6, 0x60Fu, "0.32/0 0/0.32 0.226/0.226 0.032/0.032 0.292/0.13 0.13/0.292", DisplayName = "5.1 with side speakers")]
	[DataRow(4, 0x33u, "0.421/0 0/0.421 0.359/0.22 0.22/0.359", DisplayName = "Front and back")]
	public void MixesSurroundAsWindowsDoes(int channels, uint mask, string expected)
		=> Assert.AreEqual(expected, string.Join(" ", StereoMix.For(Format(channels, mask)).Select(m => FormattableString.Invariant(
			$"{Math.Round(m.Left, 3):0.###}/{Math.Round(m.Right, 3):0.###}"))));

	/// <summary>Nothing gets louder than stereo can be, whatever the source’s speakers, and no channel that Windows mixes in is lost.</summary>
	[TestMethod]
	public void IsNeverTooLoud()
	{
		for (uint mask = 1; mask < 1 << 18; mask += 7)
		{
			var speakers = Enumerable.Range(0, 18).Where(s => (mask >> s & 1) != 0).ToArray();
			var mix = StereoMix.For(Format(speakers.Length, mask));
			Assert.AreEqual(speakers.Length, mix.Length);
			Assert.IsTrue(mix.Sum(m => m.Left) < 1.0001 && mix.Sum(m => m.Right) < 1.0001, $"Mask {mask:X}.");
			for (var i = 0; i < speakers.Length; i++)
				Assert.AreEqual(speakers.Length == 1 || speakers.Length == 2 || speakers[i] < 11, mix[i].Left + mix[i].Right > 0, $"Mask {mask:X}, channel {i}.");
		}
	}

	/// <summary>Of many channels that are for no speaker in particular, the first two are left and right, as without a mask.</summary>
	[TestMethod]
	public void TakesTheFirstTwoOfUnnamedChannels()
	{
		var mix = StereoMix.For(Format(8, 0));
		CollectionAssert.AreEqual(new[] { (1f, 0f), (0f, 1f) }, mix.Take(2).ToArray());
		Assert.IsTrue(mix.Skip(2).All(m => m == (0f, 0f)));
	}

	private static WaveFormatExtensible Format(int channels, uint mask) => new()
	{
		FormatTag = WAVE_FORMAT_EXTENSIBLE, Channels = (ushort)channels, SamplesPerSec = 48000, BitsPerSample = 32,
		ChannelMask = mask, SubFormat = KSDATAFORMAT_SUBTYPE_IEEE_FLOAT,
	};
}
