using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace JocysCom.AudioMirror;

/// <summary>
/// Reads and sets the audio delay in the settings that VLC, MPC-HC and mpv keep for the user, so that every video they play waits
/// for the sound: Windows has no such setting of its own. A player reads its settings when it starts, and VLC and MPC-HC write
/// theirs back when they close, so each is changed only while it is closed. A delay of 0 resets the player to its default, which
/// plays the sound without a delay.
/// </summary>
internal static class PlayerSettings
{
	private static readonly string AppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

	/// <summary>
	/// VLC’s settings file. Its "audio-desync" line is the audio delay in milliseconds, commented out while at its default of 0.
	/// </summary>
	private static readonly string VlcPath = Path.Combine(AppData, "vlc", "vlcrc");

	/// <summary>
	/// MPC-HC’s settings in the registry, where its Audio Switcher keeps “Audio time shift (ms)” and the box that turns it on.
	/// </summary>
	private const string MpcKey = @"Software\MPC-HC\MPC-HC\Settings";

	/// <summary>
	/// The folder of the user’s own settings for mpv, the player that comes with SVP 4; mpv makes it when it first starts. The
	/// mpv.conf in SVP’s program folder is replaced by every SVP update, and itself says to keep settings here. Its "audio-delay"
	/// option is in seconds.
	/// </summary>
	private static readonly string MpvFolder = Path.Combine(AppData, "mpv");

	private static readonly string MpvPath = Path.Combine(MpvFolder, "mpv.conf");

	private static readonly Regex VlcDelayLine = new(@"^#?audio-desync=[^\r\n]*", RegexOptions.Multiline);

	/// <summary>The audio delay VLC uses: a line that is not commented out.</summary>
	private static readonly Regex VlcDelayValue = new(@"^audio-desync=\s*(-?\d+)", RegexOptions.Multiline);

	private static readonly Regex MpvDelayOption = new(@"^audio-delay\s*=");

	/// <summary>Latin-1: the character of each byte has the same number.</summary>
	private static readonly Encoding OneByteEach = Encoding.GetEncoding(28591);

	/// <summary>VLC has settings to set: it has run on this PC.</summary>
	public static bool IsVlcFound => File.Exists(VlcPath);

	/// <summary>MPC-HC has settings to set: it has run on this PC.</summary>
	public static bool IsMpcFound
	{
		get
		{
			using var key = Registry.CurrentUser.OpenSubKey(MpcKey);
			return key is not null;
		}
	}

	/// <summary>mpv has run on this PC, SVP 4’s or another. SVP’s own settings do not tell: its setup can leave mpv out.</summary>
	public static bool IsMpvFound => Directory.Exists(MpvFolder);

	public static bool IsVlcOpen => IsRunning("vlc");

	public static bool IsMpcOpen => IsRunning("mpc-hc64") || IsRunning("mpc-hc");

	public static bool IsMpvOpen => IsRunning("mpv");

	/// <summary>Sets the delay in VLC; says what was done, and whether it was.</summary>
	public static (bool Done, string Message) SetVlc(int milliseconds)
	{
		if (!IsVlcFound)
			return (false, "VLC was not found.");
		if (IsVlcOpen)
			return (false, "VLC is open: close it and try again.");
		return Change(VlcPath, text => SetVlcDelay(text, milliseconds))
			? Done("VLC", milliseconds)
			: (false, "VLC’s settings file has no audio delay: set it in VLC.");
	}

	/// <summary>Sets the delay in MPC-HC; says what was done, and whether it was.</summary>
	public static (bool Done, string Message) SetMpc(int milliseconds)
	{
		using var key = Registry.CurrentUser.OpenSubKey(MpcKey, writable: true);
		if (key is null)
			return (false, "MPC-HC was not found.");
		if (IsMpcOpen)
			return (false, "MPC-HC is open: close it and try again.");
		// The time shift is part of the Audio Switcher and does nothing while that is off; a reset to 0 does not need it on.
		if (milliseconds != 0 && key.GetValue("EnableAudioSwitcher") is 0)
			return (false, "MPC-HC’s ‘Audio Switcher’ is off: turn it on in MPC-HC’s options and try again.");
		key.SetValue("EnableAudioTimeShift", milliseconds != 0 ? 1 : 0, RegistryValueKind.DWord);
		key.SetValue("AudioTimeShift", milliseconds, RegistryValueKind.DWord);
		return Done("MPC-HC", milliseconds);
	}

	/// <summary>
	/// Sets the delay in mpv’s settings file, which every mpv reads when it starts and none writes; says what was done, and
	/// whether it was.
	/// </summary>
	public static (bool Done, string Message) SetMpv(int milliseconds)
	{
		if (!IsMpvFound)
			return (false, "mpv was not found.");
		if (IsMpvOpen)
			return (false, "mpv is open: close it and try again.");
		Change(MpvPath, text => SetMpvDelay(text, milliseconds));
		return Done("mpv", milliseconds);
	}

	/// <summary>The audio delay in VLC’s settings, in milliseconds; null when VLC is not found, or its settings cannot be read now.</summary>
	public static int? GetVlc()
		=> IsVlcFound && TryReadText(VlcPath) is { } text ? GetVlcDelay(text) : null;

	/// <summary>
	/// The audio delay MPC-HC plays with, in milliseconds: its time shift while that and the Audio Switcher are on, otherwise 0;
	/// null when MPC-HC is not found.
	/// </summary>
	public static int? GetMpc()
	{
		using var key = Registry.CurrentUser.OpenSubKey(MpcKey);
		if (key is null)
			return null;
		// The switcher is on until MPC-HC writes otherwise.
		var on = key.GetValue("EnableAudioSwitcher") is not 0 && key.GetValue("EnableAudioTimeShift") is int shiftOn && shiftOn != 0;
		return on && key.GetValue("AudioTimeShift") is int shift ? shift : 0;
	}

	/// <summary>
	/// The audio delay in mpv’s settings file, in milliseconds, or 0 without the file; null when mpv is not found, or the file
	/// cannot be read now.
	/// </summary>
	public static int? GetMpv()
	{
		if (!IsMpvFound)
			return null;
		return !File.Exists(MpvPath) ? 0 : TryReadText(MpvPath) is { } text ? GetMpvDelay(text) : null;
	}

	/// <summary>
	/// VLC’s settings text with the audio delay set, or commented out at its default for 0, as VLC writes a default; null when
	/// the text has no audio delay line.
	/// </summary>
	public static string? SetVlcDelay(string text, int milliseconds)
		=> VlcDelayLine.IsMatch(text)
			? VlcDelayLine.Replace(text, milliseconds == 0 ? "#audio-desync=0" : $"audio-desync={milliseconds}")
			: null;

	/// <summary>The audio delay in VLC’s settings text, in milliseconds: VLC’s default, 0, while its line is commented out.</summary>
	public static int GetVlcDelay(string text)
		=> VlcDelayValue.Matches(text).Cast<Match>().LastOrDefault() is { } match
			&& int.TryParse(match.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var delay)
			? delay : 0;

	/// <summary>
	/// mpv’s settings text with the audio delay set, in seconds as mpv takes it, or removed for 0. A new option goes after the
	/// last option before the first profile.
	/// </summary>
	public static string SetMpvDelay(string text, int milliseconds)
	{
		var newline = text.Contains("\r\n") ? "\r\n" : "\n";
		var option = "audio-delay=" + (milliseconds / 1000.0).ToString("0.###", CultureInfo.InvariantCulture);
		var lines = SplitLines(text).ToList();
		var found = MpvDelayLines(lines).ToList();
		// From the last, so that removing a line moves none of those still to change.
		foreach (var i in Enumerable.Reverse(found))
		{
			if (milliseconds == 0)
				lines.RemoveAt(i);
			else
				lines[i] = option;
		}
		if (found.Count == 0 && milliseconds != 0)
		{
			var firstProfile = lines.FindIndex(l => IsMpvProfile(l.Trim()));
			var index = firstProfile < 0 ? lines.Count : firstProfile;
			while (index > 0 && lines[index - 1].Trim().Length == 0)
				index--;
			lines.Insert(index, option);
		}
		return string.Join(newline, lines);
	}

	/// <summary>The audio delay in mpv’s settings text, in milliseconds: the last option for every video, as mpv takes it; 0 without one.</summary>
	public static int GetMpvDelay(string text)
	{
		var lines = SplitLines(text);
		var delay = 0;
		foreach (var i in MpvDelayLines(lines))
		{
			var value = lines[i].Substring(lines[i].IndexOf('=') + 1).Split('#')[0].Trim().Trim('"');
			if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
				delay = (int)Math.Round(seconds * 1000);
		}
		return delay;
	}

	/// <summary>A settings text’s lines, which can end in either way, even within one file.</summary>
	private static string[] SplitLines(string text) => text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);

	/// <summary>
	/// The lines of mpv’s settings text with an audio delay for every video. Only options outside a profile apply to every video:
	/// those before the first [profile] line, or after a [default] one.
	/// </summary>
	private static IEnumerable<int> MpvDelayLines(IReadOnlyList<string> lines)
	{
		var everyVideo = true;
		for (var i = 0; i < lines.Count; i++)
		{
			var line = lines[i].Trim();
			if (line.StartsWith("[", StringComparison.Ordinal))
				everyVideo = !IsMpvProfile(line);
			else if (everyVideo && MpvDelayOption.IsMatch(line))
				yield return i;
		}
	}

	/// <summary>A [profile] line, whose options apply only while that profile is in use: any but [default].</summary>
	private static bool IsMpvProfile(string line)
		=> line.StartsWith("[", StringComparison.Ordinal) && !line.StartsWith("[default]", StringComparison.Ordinal);

	private static (bool Done, string Message) Done(string player, int milliseconds)
		=> (true, milliseconds == 0 ? $"{player}: reset to 0\u00a0ms." : $"{player}: {milliseconds}\u00a0ms.");

	/// <summary>Changes a settings file; every byte that the change leaves alone stays as it is.</summary>
	/// <param name="path">The file, made if there is none.</param>
	/// <param name="change">Gives the new text for the file’s, or null to leave the file as it is.</param>
	/// <returns>False when it gave null.</returns>
	internal static bool Change(string path, Func<string, string?> change)
	{
		var (text, encoding) = File.Exists(path) ? ReadText(path) : ("", Encoding.ASCII);
		if (change(text) is not { } changed)
			return false;
		if (changed == text)
			return true;
		var bytes = encoding.GetPreamble().Concat(encoding.GetBytes(changed)).ToArray();
		SafeFile.Write(path, stream => stream.Write(bytes, 0, bytes.Length));
		return true;
	}

	/// <summary>
	/// A settings file’s text, and its encoding: UTF-8 with a byte order mark, as VLC writes it. Without the mark the encoding is not
	/// known, so each byte becomes one character and goes back as it was: the lines read and changed here are plain ASCII.
	/// </summary>
	private static (string Text, Encoding Encoding) ReadText(string path)
	{
		var bytes = File.ReadAllBytes(path);
		var mark = Encoding.UTF8.GetPreamble();
		return bytes.Take(mark.Length).SequenceEqual(mark)
			? (Encoding.UTF8.GetString(bytes, mark.Length, bytes.Length - mark.Length), Encoding.UTF8)
			: (OneByteEach.GetString(bytes), OneByteEach);
	}

	/// <summary>A settings file’s text; null while it cannot be read, as while its player writes it.</summary>
	private static string? TryReadText(string path)
	{
		try
		{
			return ReadText(path).Text;
		}
		catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
		{
			return null;
		}
	}

	private static bool IsRunning(string processName)
	{
		var processes = Process.GetProcessesByName(processName);
		foreach (var process in processes)
			process.Dispose();
		return processes.Length > 0;
	}
}
