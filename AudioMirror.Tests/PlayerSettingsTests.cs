using System.IO;
using System.Text;

namespace JocysCom.AudioMirror.Tests;

/// <summary>The changes to VLC’s and mpv’s settings text, tested on made-up text: the user’s players and their settings are never changed.</summary>
[TestClass]
public class PlayerSettingsTests
{
	private const string Vlc = "[core] # core program\n\n# Audio desynchronization compensation (integer)\n#audio-desync=0\n\n"
		+ "# Replay gain mode (string)\n#audio-replay-gain-mode=none\n";

	/// <summary>Whatever players this PC has: a delay is read from each one found, and from no other.</summary>
	[TestMethod]
	public void ReadsTheDelayOfThePlayersFound()
	{
		Assert.AreEqual(PlayerSettings.IsVlcFound, PlayerSettings.GetVlc() is not null, "VLC");
		Assert.AreEqual(PlayerSettings.IsMpcFound, PlayerSettings.GetMpc() is not null, "MPC-HC");
		Assert.AreEqual(PlayerSettings.IsMpvFound, PlayerSettings.GetMpv() is not null, "mpv");
	}

	[TestMethod]
	public void SetsVlcsAudioDelay()
	{
		var text = PlayerSettings.SetVlcDelay(Vlc, -245);
		Assert.AreEqual(Vlc.Replace("#audio-desync=0", "audio-desync=-245"), text);
		Assert.AreEqual(Vlc.Replace("#audio-desync=0", "audio-desync=-100"), PlayerSettings.SetVlcDelay(text!, -100),
			"A delay set before is replaced.");
	}

	/// <summary>VLC writes a setting at its default commented out, so a reset leaves the line as VLC would.</summary>
	[TestMethod]
	public void ResetsVlcsAudioDelay()
		=> Assert.AreEqual(Vlc, PlayerSettings.SetVlcDelay(PlayerSettings.SetVlcDelay(Vlc, -245)!, 0));

	[TestMethod]
	public void KeepsVlcsLineEnds()
	{
		var windows = Vlc.Replace("\n", "\r\n");
		Assert.AreEqual(windows.Replace("#audio-desync=0", "audio-desync=-245"), PlayerSettings.SetVlcDelay(windows, -245));
	}

	[TestMethod]
	public void LeavesTextWithoutTheAudioDelay()
		=> Assert.IsNull(PlayerSettings.SetVlcDelay("[core] # core program\n#volume-step=12.8\n", -245));

	[TestMethod]
	public void ReadsVlcsAudioDelay()
	{
		Assert.AreEqual(0, PlayerSettings.GetVlcDelay(Vlc), "Commented out, the delay is VLC's default.");
		Assert.AreEqual(-245, PlayerSettings.GetVlcDelay(PlayerSettings.SetVlcDelay(Vlc, -245)!));
		Assert.AreEqual(-245, PlayerSettings.GetVlcDelay(PlayerSettings.SetVlcDelay(Vlc.Replace("\n", "\r\n"), -245)!), "Windows line ends.");
	}

	/// <summary>mpv takes the delay in seconds.</summary>
	[TestMethod]
	public void AddsMpvsAudioDelay()
	{
		Assert.AreEqual("audio-delay=-0.245\n", PlayerSettings.SetMpvDelay("", -245), "A new settings file.");
		Assert.AreEqual("vo=gpu\naudio-delay=-1.5\n", PlayerSettings.SetMpvDelay("vo=gpu\n", -1500));
	}

	[TestMethod]
	public void ReplacesMpvsAudioDelay()
	{
		Assert.AreEqual("audio-delay=-0.1\nvo=gpu\n", PlayerSettings.SetMpvDelay("audio-delay=0.3\nvo=gpu\n", -100));
		Assert.AreEqual("audio-delay=-0.1\n", PlayerSettings.SetMpvDelay("  audio-delay = 0.3\n", -100), "mpv allows spaces.");
		Assert.AreEqual("#audio-delay=0.3\naudio-delay=-0.1\n", PlayerSettings.SetMpvDelay("#audio-delay=0.3\n", -100),
			"A comment is left as it is.");
	}

	/// <summary>An option after a [profile] line applies only while that profile is in use.</summary>
	[TestMethod]
	public void PutsMpvsAudioDelayBeforeItsProfiles()
	{
		const string text = "vo=gpu\n\n[slow]\naudio-delay=0.5\n";
		Assert.AreEqual("vo=gpu\naudio-delay=-0.245\n\n[slow]\naudio-delay=0.5\n", PlayerSettings.SetMpvDelay(text, -245));
		Assert.AreEqual("audio-delay=-0.245\n[slow]\naudio-delay=0.5\n", PlayerSettings.SetMpvDelay("[slow]\naudio-delay=0.5\n", -245));
		Assert.AreEqual("[slow]\nhr-seek=yes\n[default]\naudio-delay=-0.245\n",
			PlayerSettings.SetMpvDelay("[slow]\nhr-seek=yes\n[default]\naudio-delay=0.2\n", -245),
			"After a [default] line, options apply to every video again.");
	}

	/// <summary>Without the option, mpv plays the sound without a delay.</summary>
	[TestMethod]
	public void ResetsMpvsAudioDelay()
	{
		Assert.AreEqual("vo=gpu\n", PlayerSettings.SetMpvDelay("vo=gpu\naudio-delay=-0.245\n", 0));
		Assert.AreEqual("vo=gpu\n[slow]\naudio-delay=0.5\n", PlayerSettings.SetMpvDelay("vo=gpu\n[slow]\naudio-delay=0.5\n", 0),
			"A profile's own delay is kept.");
		Assert.AreEqual("", PlayerSettings.SetMpvDelay("", 0), "Nothing to reset in a new settings file.");
	}

	[TestMethod]
	public void KeepsMpvsLineEnds()
		=> Assert.AreEqual("vo=gpu\r\naudio-delay=-0.245\r\n", PlayerSettings.SetMpvDelay("vo=gpu\r\n", -245));

	/// <summary>As in a file that two programs wrote: each line ends where mpv ends it, so no other option goes with the delay.</summary>
	[TestMethod]
	public void KeepsMpvsOtherOptionsWithBothLineEnds()
	{
		const string text = "audio-delay=0.1\nvo=gpu\nhwdec=auto\r\n";
		Assert.AreEqual("audio-delay=-0.245\r\nvo=gpu\r\nhwdec=auto\r\n", PlayerSettings.SetMpvDelay(text, -245));
		Assert.AreEqual("vo=gpu\r\nhwdec=auto\r\n", PlayerSettings.SetMpvDelay(text, 0));
	}

	/// <summary>Whatever encoding the user’s file has: their own letters, as in a comment or a path, are never spoilt.</summary>
	[TestMethod]
	[DataRow(1252, false, DisplayName = "Windows’ Western European")]
	[DataRow(1257, false, DisplayName = "Windows’ Baltic")]
	[DataRow(65001, false, DisplayName = "UTF-8")]
	[DataRow(65001, true, DisplayName = "UTF-8 with a byte order mark, as VLC writes it")]
	public void KeepsTheFilesOtherBytes(int codePage, bool hasMark)
	{
		var path = Path.GetTempFileName();
		try
		{
			byte[] Bytes(string delay) => (hasMark ? new byte[] { 0xEF, 0xBB, 0xBF } : Array.Empty<byte>())
				.Concat(Encoding.GetEncoding(codePage).GetBytes($"audio-delay={delay}\n# für Žanas é\nvo=gpu\n")).ToArray();
			File.WriteAllBytes(path, Bytes("0.1"));
			Assert.IsTrue(PlayerSettings.Change(path, text => PlayerSettings.SetMpvDelay(text, -245)));
			CollectionAssert.AreEqual(Bytes("-0.245"), File.ReadAllBytes(path));
			Assert.IsFalse(PlayerSettings.Change(path, _ => null), "Nothing to change.");
			CollectionAssert.AreEqual(Bytes("-0.245"), File.ReadAllBytes(path));
			Assert.IsFalse(File.Exists(path + ".tmp"), "The temporary file should be gone.");
		}
		finally
		{
			File.Delete(path);
		}
	}

	[TestMethod]
	public void ReadsMpvsAudioDelay()
	{
		Assert.AreEqual(0, PlayerSettings.GetMpvDelay(""), "Without the option, mpv plays the sound without a delay.");
		Assert.AreEqual(-245, PlayerSettings.GetMpvDelay(PlayerSettings.SetMpvDelay("vo=gpu\r\n", -245)));
		Assert.AreEqual(-245, PlayerSettings.GetMpvDelay("  audio-delay = -0.245 # the headphones\n"), "Spaces and a comment.");
		Assert.AreEqual(0, PlayerSettings.GetMpvDelay("#audio-delay=-0.245\n[slow]\naudio-delay=0.5\n"), "A comment, and a profile's own delay.");
		Assert.AreEqual(-100, PlayerSettings.GetMpvDelay("audio-delay=0.3\n[slow]\nhr-seek=yes\n[default]\naudio-delay=-0.1\n"),
			"After a [default] line, options apply to every video again, and mpv takes the last.");
	}
}
