using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using JocysCom.AudioMirror.Tests;
using JocysCom.ClassLibrary.Controls.Themes;

namespace JocysCom.AudioMirror.WindowTests;

/// <summary>
/// Audio Mirror’s window in the user’s situations, on a Windows desktop of the tests’ own that is never shown. Each test reports
/// every check it makes, ok or WRONG, in its output, and fails when one is WRONG.
/// </summary>
[TestClass]
public class WindowTests
{
	[DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr security);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool SetThreadDesktop(IntPtr desktop);

	[DllImport("imm32.dll")]
	private static extern bool ImmDisableIME(int thread);

	private const uint GenericAll = 0x10000000;

	/// <summary>Windows moves no thread that has a window to another desktop.</summary>
	private const int ErrorBusy = 170;

	/// <summary>Asks for the test of Windows’ folder dialog, which notes the folders it shows in the user’s registry.</summary>
	private const string FolderDialogSwitch = "AUDIOMIRROR_FOLDER_DIALOG";

	private static IntPtr _desktop;
	private static Dispatcher? _app;

	[TestMethod]
	public void FirstStart() => Play(Scenarios.FirstStart);

	[TestMethod]
	public void ComesAndGoes() => Play(Scenarios.ComesAndGoes);

	[TestMethod]
	public void AwayPhones() => Play(Scenarios.AwayPhones);

	[TestMethod]
	public void ManyPhones() => Play(Scenarios.ManyPhones);

	[TestMethod]
	public void ASlowerDevice() => Play(Scenarios.ASlowerDevice);

	[TestMethod]
	public void Automatic() => Play(Scenarios.Automatic);

	[TestMethod]
	public void TypedDelays() => Play(Scenarios.TypedDelays);

	[TestMethod]
	public void TypedInTheList() => Play(Scenarios.TypedInTheList);

	[TestMethod]
	public void EnterInTheList() => Play(Scenarios.EnterInTheList);

	[TestMethod]
	public void TheKeyboard() => Play(Scenarios.TheKeyboard);

	[TestMethod]
	public void HeardSource() => Play(Scenarios.HeardSource);

	[TestMethod]
	public void SourceSwitch() => Play(Scenarios.SourceSwitch);

	[TestMethod]
	public void FixedDelay() => Play(Scenarios.FixedDelay);

	[TestMethod]
	public void NotMeasured() => Play(Scenarios.NotMeasured);

	[TestMethod]
	public void RowsStay() => Play(Scenarios.RowsStay);

	[TestMethod]
	public void Hiccups() => Play(Scenarios.Hiccups);

	[TestMethod]
	public void Problems() => Play(Scenarios.Problems);

	[TestMethod]
	public void TheLog() => Play(Scenarios.TheLog);

	[TestMethod]
	public void ACrash() => Play(Scenarios.ACrash);

	[TestMethod]
	public void ScreenReaders() => Play(Scenarios.ScreenReaders);

	[TestMethod]
	public void TheHelp() => Play(Scenarios.TheHelp);

	[TestMethod]
	public void TheFont() => Play(Scenarios.TheFont);

	[TestMethod]
	public void SharpText() => Play(Scenarios.SharpText);

	[TestMethod]
	public void StateColours() => Play(Scenarios.StateColours);

	[TestMethod]
	public void Sound() => Play(Scenarios.Sound);

	/// <summary>
	/// Browse on the Log tab. Only when asked for, with the environment variable AUDIOMIRROR_FOLDER_DIALOG=1, as in
	/// dotnet test --environment AUDIOMIRROR_FOLDER_DIALOG=1: Windows notes in the user’s registry the folders its dialog shows,
	/// and the test puts them back after it.
	/// </summary>
	[TestMethod]
	public void LogFolder()
	{
		if (Environment.GetEnvironmentVariable(FolderDialogSwitch) != "1")
			Assert.Inconclusive($"Windows’ folder dialog notes its folders in the user’s registry: run with {FolderDialogSwitch}=1.");
		Play(() => FolderCheck.Run(Scenarios.Folder, _desktop));
	}

	/// <summary>
	/// Makes the desktop and the folder of the test run, and starts the application on that desktop. As in AudioMirror.Tests, WPF
	/// leaves out pens and touch screens, whose thread a test run would wait for when it closes.
	/// </summary>
	[AssemblyInitialize]
	public static void StartTheApp(TestContext context)
	{
		AppContext.SetSwitch("Switch.System.Windows.Input.Stylus.DisableStylusAndTouchSupport", true);
		// On a desktop of its own, Windows’ text services answer a new window late, or never.
		ImmDisableIME(-1);
		var run = "AudioMirror.WindowTests." + Process.GetCurrentProcess().Id;
		Scenarios.Folder = Path.Combine(Path.GetTempPath(), run);
		Directory.CreateDirectory(Scenarios.Folder);
		// The settings, the log’s files and a crash’s file go there, never to the user’s own.
		typeof(AppSettings).GetField("<DefaultPath>k__BackingField", Stage.Any)!.SetValue(null, Path.Combine(Scenarios.Folder, "Settings.xml"));
		_desktop = CreateDesktop(run, IntPtr.Zero, IntPtr.Zero, 0, GenericAll, IntPtr.Zero);
		if (_desktop == IntPtr.Zero)
			throw new Win32Exception();
		_app = StartOnTheDesktop();
	}

	/// <summary>Ends the application and its thread, which would otherwise hold the test run up, and deletes the folder of the run.</summary>
	[AssemblyCleanup]
	public static void EndTheApp()
	{
		if (_app is not null)
		{
			_app.InvokeShutdown();
			_app.Thread.Join();
		}
		if (Directory.Exists(Scenarios.Folder))
			Directory.Delete(Scenarios.Folder, true);
	}

	/// <summary>
	/// Starts the application on a thread of the hidden desktop. COM gives the process’s first thread of a single-threaded apartment
	/// a window as it starts, and Windows moves no thread with a window: that one then waits while the next one moves.
	/// </summary>
	private static Dispatcher StartOnTheDesktop()
	{
		Dispatcher? dispatcher = null;
		Exception? failure = null;
		using var started = new ManualResetEventSlim();
		void Run(bool again)
		{
			if (!SetThreadDesktop(_desktop))
			{
				var error = Marshal.GetLastWin32Error();
				if (error == ErrorBusy && !again)
				{
					Start(() => Run(true)).Join();
					return;
				}
				failure = new Win32Exception(error);
				started.Set();
				return;
			}
			try
			{
				// The window’s icon and the theme’s dark colours are resources of Audio Mirror itself, which a test process does not start with.
				Application.ResourceAssembly = typeof(MainWindow).Assembly;
				ThemeHelper.InitOnStartup(typeof(MainWindow).Assembly);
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
		}
		Start(() => Run(false));
		started.Wait();
		return dispatcher ?? throw new InvalidOperationException("The application did not start.", failure);
	}

	private static Thread Start(ThreadStart run)
	{
		var thread = new Thread(run) { IsBackground = true };
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		return thread;
	}

	/// <summary>
	/// Plays a scenario through on the application’s thread, without the log’s files of the one before, a crash’s among them; then
	/// shows the report, and fails the test with what it threw or with the checks that were WRONG.
	/// </summary>
	private static void Play(Action scenario)
	{
		Exception? failure = null;
		_app!.Invoke(() =>
		{
			Stage.Begin();
			var logs = Path.Combine(Scenarios.Folder, "Logs");
			if (Directory.Exists(logs))
				Directory.Delete(logs, true);
			try
			{
				scenario();
			}
			catch (Exception ex)
			{
				failure = ex;
			}
		});
		Console.WriteLine(Stage.Findings);
		if (failure is not null)
			ExceptionDispatchInfo.Capture(failure).Throw();
		Assert.AreEqual(0, Stage.Wrong, $"Checks that found something else than wanted:{Environment.NewLine}{Stage.WrongFindings}");
	}
}
