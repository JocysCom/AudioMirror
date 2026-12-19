using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace JocysCom.AudioMirror;

/// <summary>
/// Shows each video player’s own icon on its button, read from the player installed on this PC, as the Start menu does. Audio
/// Mirror comes without them: VLC’s cone is a trademark that only open-source programs may come with, and the pictures of the
/// players’ icons on the internet have licences of their own.
/// </summary>
internal static class PlayerIcons
{
	/// <summary>VLC’s program, where its setup told Windows it is; null when it is not installed.</summary>
	public static string? FindVlc() => AppPath("vlc.exe");

	/// <summary>MPC-HC’s program, where it noted in its settings that it is; null when it has not run or is gone.</summary>
	public static string? FindMpc()
		=> Existing(Registry.GetValue(@"HKEY_CURRENT_USER\Software\MPC-HC\MPC-HC", "ExePath", null));

	/// <summary>
	/// mpv’s program: SVP 4’s, in the folder SVP’s setup offers, otherwise the one that told Windows where it is; null when there
	/// is neither.
	/// </summary>
	public static string? FindMpv()
		=> new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles }
			.Select(f => Existing(Path.Combine(Environment.GetFolderPath(f), "SVP 4", "mpv64", "mpv.exe")))
			.FirstOrDefault(p => p is not null) ?? AppPath("mpv.exe");

	/// <summary>Puts the player’s icon before the name on its button. Until the player is found, the button keeps the name alone.</summary>
	public static void Show(Button button, Func<string?> findPlayer)
	{
		// The name is no longer all there is on the button once the icon is shown.
		if (button.Content is not string name || findPlayer() is not { } player)
			return;
		// As many pixels as the theme’s icons have on this screen: the player has icons of several sizes, each drawn for its own.
		var size = (double)button.FindResource("IconSize") * VisualTreeHelper.GetDpi(button).DpiScaleX;
		if (Load(player, (int)Math.Round(size)) is not { } icon)
			return;
		button.Content = new StackPanel { Children = { new Image { Source = icon }, new Label { Content = name } } };
		// Screen readers take a button’s name from its text only while that is all there is on it.
		AutomationProperties.SetName(button, name.Replace("_", ""));
	}

	/// <summary>A program’s icon, so many pixels wide and high; null when it has none.</summary>
	internal static BitmapSource? Load(string program, int pixels)
	{
		if (PrivateExtractIcons(program, 0, pixels, pixels, out var icon, out _, 1, 0) != 1 || icon == IntPtr.Zero)
			return null;
		try
		{
			return Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
		}
		finally
		{
			DestroyIcon(icon);
		}
	}

	/// <summary>A program, where it told Windows it is, for this user or for all; null when it did not, or is gone.</summary>
	private static string? AppPath(string program)
		=> new[] { "HKEY_CURRENT_USER", "HKEY_LOCAL_MACHINE" }
			.Select(root => Existing(Registry.GetValue($@"{root}\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{program}", "", null)))
			.FirstOrDefault(p => p is not null);

	private static string? Existing(object? path) => path is string file && File.Exists(file) ? file : null;

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern uint PrivateExtractIcons(string file, int index, int width, int height, out IntPtr icon, out uint id, uint count, uint flags);

	[DllImport("user32.dll")]
	private static extern bool DestroyIcon(IntPtr icon);
}
