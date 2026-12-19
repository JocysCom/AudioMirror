using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using JocysCom.AudioMirror.Network;
using JocysCom.ClassLibrary.Controls;

// Windows’ DLLs load from Windows’ own folder alone, never one of the same name beside the program, as another download may be.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace JocysCom.AudioMirror;

/// <summary>
/// The program, from its start to its end: one copy of it runs, with the window and the notification area icon. A copy started with
/// Windows’ permission only makes the change it is asked for.
/// </summary>
public partial class App : Application
{
	/// <summary>
	/// The name of the lock Audio Mirror holds while it runs, since a second copy of the program would write every sound to the
	/// devices twice, and of the message a copy started later sends to it.
	/// </summary>
	private const string AppId = @"Local\JocysCom.AudioMirror";

	/// <summary>The notification area icon and menu, minimizing to it, and starting with Windows, as in other Jocys.com programs.</summary>
	private TrayManager? _trayManager;

	private MainWindow? _window;

	protected override void OnStartup(StartupEventArgs e)
	{
		base.OnStartup(e);
		// A copy started with Windows’ permission for one change that needs an administrator: it makes the change and ends,
		// while the copy the user runs goes on.
		if (AdminTasks.Run(e.Args) is { } result)
		{
			Shutdown(result);
			return;
		}
		// Started again, from the taskbar for example, Audio Mirror brings the copy already running to the front and ends.
		// Windows lets only the program the user has just started come to the front, so this copy passes that on first.
		AllowSetForegroundWindow(AnyProcess);
		StartHelper.Initialize(AppId);
		if (!StartHelper.AllowToRun(true))
		{
			Shutdown();
			return;
		}
		AppSettings settings;
		try
		{
			settings = AppSettings.Load(AppSettings.DefaultPath);
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			// Not with the defaults, which it would save over the user’s settings.
			MessageBox.Show($"Audio Mirror did not start, as its settings could not be opened: {ex.Message}", AudioMirror.MainWindow.AppTitle,
				MessageBoxButton.OK, MessageBoxImage.Error);
			Shutdown();
			return;
		}
		var logFiles = new LogFiles(settings);
		logFiles.WatchForCrashes();
		AppTheme.Start(this, settings.Theme);
		AppFonts.Show(settings, Resources);
		// The tray manager’s own hidden window becomes the main window, and owns the one below.
		_trayManager = new TrayManager();
		_trayManager.OnExitClick += (s, args) => Shutdown();
		_trayManager.SetSettigns(settings);
		// Windows starts the copy started last: the program may have been moved since the user chose this, or a newer one unpacked elsewhere.
		if (settings is ITrayManagerSettings { StartWithWindows: true } start)
			_trayManager.UpdateWindowsStart(true, start.StartWithWindowsState);
		_trayManager.CreateTrayIcon();
		_window = new MainWindow(settings, logFiles);
		_trayManager.SetTrayFromWindow(_window);
		_trayManager.UseSmallTrayIcon(typeof(App).Assembly);
		_trayManager.SetWindow(_window);
		// The hidden main window is there all the time, also while Audio Mirror waits in the notification area, so it hears a
		// copy started later and shows the window.
		HwndSource.FromHwnd(new WindowInteropHelper(this.MainWindow).Handle).AddHook(StartHelper.CustomWndProc);
		StartHelper.OnRestore += (s, args) => _trayManager?.RestoreFromTray(true);
		// Shows the window; started with Windows, it waits in the notification area instead.
		_trayManager.ProcessGetCommandLineArgs();
	}

	/// <summary>
	/// Closes the window now, as the user signs out or shuts Windows down, so that Windows gets its default devices back. Left to
	/// itself the program closes it a little later, when Windows may have ended the program already.
	/// </summary>
	protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
	{
		base.OnSessionEnding(e);
		_window?.Close();
	}

	protected override void OnExit(ExitEventArgs e)
	{
		_trayManager?.Dispose();
		StartHelper.Dispose();
		base.OnExit(e);
	}

	/// <summary>Any program, for <see cref="AllowSetForegroundWindow"/> (ASFW_ANY): the running copy’s process is not known here.</summary>
	private const int AnyProcess = -1;

	[DllImport("user32.dll")]
	private static extern bool AllowSetForegroundWindow(int processId);
}
