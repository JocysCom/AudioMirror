using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using JocysCom.ClassLibrary.Controls.Themes;

namespace JocysCom.AudioMirror;

/// <summary>
/// Shows Audio Mirror in the Jocys.com theme, dark or light as chosen on the Options tab. System follows Windows’ setting for
/// apps, and its changes; with a high-contrast theme on, it keeps the light colours. App.xaml merges the theme’s light colours;
/// ThemeHelper adds the dark ones on top, and the title bar is asked to match.
/// </summary>
internal static class AppTheme
{
	/// <summary>DWMWA_USE_IMMERSIVE_DARK_MODE: a dark title bar, on Windows 10 version 2004 and later.</summary>
	private const int DarkTitleBar = 20;

	/// <summary>The same setting under its number on Windows 10 versions 1903 and 1909.</summary>
	private const int DarkTitleBarBefore2004 = 19;

	private static Application? _application;
	private static bool? _isDark;

	/// <summary>The theme chosen on the Options tab, which the page that listeners open follows too.</summary>
	public static ThemeType Choice { get; private set; }

	/// <summary>
	/// Applies the theme chosen now, and the Windows setting whenever it changes while System is chosen. Call once at startup,
	/// before the window opens.
	/// </summary>
	public static void Start(Application application, ThemeType choice)
	{
		_application = application;
		Choice = choice;
		ThemeHelper.InitOnStartup(application.GetType().Assembly);
		ThemeHelper.ThemeChanged += (_, _) => application.Dispatcher.InvokeAsync(Apply);
		Apply();
	}

	/// <summary>Shows another theme at once, in every window.</summary>
	public static void Choose(ThemeType choice)
	{
		Choice = choice;
		Apply();
	}

	/// <summary>Whether a choice shows the dark colours: System as Windows apps are set, and light under a high-contrast theme.</summary>
	internal static bool IsDark(ThemeType choice, bool appsUseLightTheme, bool highContrast)
		=> choice == ThemeType.Auto ? !appsUseLightTheme && !highContrast : choice == ThemeType.Dark;

	/// <summary>Gives the window’s title bar the theme’s colours as soon as Windows creates it.</summary>
	public static void Attach(Window window) => window.SourceInitialized += (_, _) => SetTitleBar(window);

	private static void Apply()
	{
		if (_application is null)
			return;
		var isDark = IsDark(Choice, ThemeHelper.WindowsAppsUseLightTheme(), SystemParameters.HighContrast);
		if (isDark == _isDark)
			return;
		_isDark = isDark;
		ThemeHelper.SwitchTheme(_application.Resources, isDark ? ThemeType.Dark : ThemeType.Light);
		foreach (Window window in _application.Windows)
			SetTitleBar(window);
	}

	private static void SetTitleBar(Window window)
	{
		var handle = new WindowInteropHelper(window).Handle;
		if (handle == IntPtr.Zero)
			return;
		var dark = _isDark == true ? 1 : 0;
		if (DwmSetWindowAttribute(handle, DarkTitleBar, ref dark, sizeof(int)) != 0)
			DwmSetWindowAttribute(handle, DarkTitleBarBefore2004, ref dark, sizeof(int));
	}

	[DllImport("dwmapi.dll")]
	private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
