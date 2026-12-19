using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;

namespace JocysCom.AudioMirror.Tests;

/// <summary>What the tests of windows and controls share: WPF’s application and threads, and the program’s source files.</summary>
[TestClass]
public class TestApp
{
	/// <summary>
	/// The thread the windows are shown on, with the one application a test run may make and the theme it loads: the theme’s
	/// brushes belong to that thread, so a window shown on any other cannot draw with them.
	/// </summary>
	private static readonly Lazy<Dispatcher> AppDispatcher = new(Start);

	/// <summary>The solution’s folder, for tests that read its files.</summary>
	internal static string Folder { get; } = GetFolder();

	/// <summary>The main window’s markup.</summary>
	internal static string WindowMarkup => File.ReadAllText(Path.Combine(Folder, "AudioMirror", "MainWindow.xaml"));

	/// <summary>
	/// Leaves out WPF’s support for pens and touch screens, which no test needs: on a PC with such a screen, a window starts a
	/// thread for it, and a test run would wait for that thread when it closes.
	/// </summary>
	[AssemblyInitialize]
	public static void LeaveOutTouch(TestContext context)
		=> AppContext.SetSwitch("Switch.System.Windows.Input.Stylus.DisableStylusAndTouchSupport", true);

	/// <summary>
	/// Ends the application and its thread after the last test: left running, they would hold the test run up when it closes, now
	/// and then for good.
	/// </summary>
	[AssemblyCleanup]
	public static void End()
	{
		if (!AppDispatcher.IsValueCreated)
			return;
		AppDispatcher.Value.InvokeShutdown();
		AppDispatcher.Value.Thread.Join();
	}

	/// <summary>Runs a check on the application’s thread, with the theme, and fails the test with whatever the check throws.</summary>
	internal static void Run(Action check)
	{
		ExceptionDispatchInfo? failure = null;
		AppDispatcher.Value.Invoke(() => { failure = Catch(check); });
		failure?.Throw();
	}

	/// <summary>Runs a check on a thread of its own, as WPF needs, and fails the test with whatever the check throws.</summary>
	internal static void RunOnItsOwnThread(Action check)
	{
		ExceptionDispatchInfo? failure = null;
		var thread = new Thread(() => { failure = Catch(check); });
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		thread.Join();
		failure?.Throw();
	}

	/// <summary>Lets the window lay out, load and run its triggers.</summary>
	internal static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

	/// <summary>Runs a check; returns what it throws, with the line that threw it, or null once it passed.</summary>
	private static ExceptionDispatchInfo? Catch(Action check)
	{
		try
		{
			check();
			return null;
		}
		catch (Exception ex)
		{
			return ExceptionDispatchInfo.Capture(ex);
		}
	}

	/// <summary>Makes the application on a thread of its own, loads the theme, and keeps the thread running checks.</summary>
	private static Dispatcher Start()
	{
		Dispatcher? dispatcher = null;
		Exception? failure = null;
		using var started = new ManualResetEventSlim();
		var thread = new Thread(() =>
		{
			try
			{
				new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }.Resources = AppResources.Load();
				dispatcher = Dispatcher.CurrentDispatcher;
			}
			catch (Exception ex)
			{
				failure = ex;
			}
			finally
			{
				started.Set();
			}
			if (dispatcher is not null)
				Dispatcher.Run();
		}) { IsBackground = true };
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		started.Wait();
		return dispatcher ?? throw new InvalidOperationException("The application did not start.", failure);
	}

	private static string GetFolder([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, ".."));
}
