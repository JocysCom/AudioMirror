using static JocysCom.AudioMirror.Audio.CoreAudio;

namespace JocysCom.AudioMirror.Audio;

/// <summary>
/// Mixes sound with any number of channels into stereo, as Windows does: the centre, where films have their speech, goes to both
/// sides, and the surround channels mostly to their own.
/// </summary>
internal static class StereoMix
{
	/// <summary>
	/// How much of each speaker’s sound goes to the left and to the right, as Windows’ own converter mixes it (its Audio Resampler
	/// DSP, measured). In the order of a format’s channel mask: front left and right, centre, low frequencies, back left and right,
	/// left and right of the centre, back centre, side left and right. The speakers after these, above the listener, are left out
	/// there too.
	/// </summary>
	private static readonly (float Left, float Right)[] Speakers =
	{
		(1, 0), (0, 1), (0.707f, 0.707f), (0.1f, 0.1f), (0.853f, 0.522f), (0.522f, 0.853f),
		(0.924f, 0.383f), (0.383f, 0.924f), (0.707f, 0.707f), (0.914f, 0.406f), (0.406f, 0.914f),
	};

	/// <summary>
	/// How much of each of the format’s channels goes to the left and to the right. The parts of a side add up to no more than 1, so
	/// the mix is never louder than the loudest sound of a single channel.
	/// </summary>
	public static (float Left, float Right)[] For(WaveFormatExtensible format)
	{
		int channels = format.Channels;
		if (channels == 1)
			return new[] { (1f, 1f) };
		// Two channels are left and right, and so are the first two of a format that does not say which speakers its channels are for.
		var mask = channels > 2 && format.FormatTag == WAVE_FORMAT_EXTENSIBLE && format.ChannelMask != 0 ? format.ChannelMask : 0x3;
		var mix = new (float Left, float Right)[channels];
		var channel = 0;
		for (var speaker = 0; speaker < Speakers.Length && channel < channels; speaker++)
		{
			if ((mask >> speaker & 1) != 0)
				mix[channel++] = Speakers[speaker];
		}
		var loudest = Math.Max(1, Math.Max(mix.Sum(m => m.Left), mix.Sum(m => m.Right)));
		return mix.Select(m => (m.Left / loudest, m.Right / loudest)).ToArray();
	}
}
