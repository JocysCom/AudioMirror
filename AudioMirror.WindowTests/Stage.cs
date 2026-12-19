using System.Collections.ObjectModel;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using JocysCom.AudioMirror.Audio;
using JocysCom.AudioMirror.Network;
using JocysCom.AudioMirror.Tests;
using JocysCom.ClassLibrary.Controls.Themes;

namespace JocysCom.AudioMirror.WindowTests;

/// <summary>A player made up for the check: its delay, and whether it is open.</summary>
internal sealed class FakePlayer
{
	public FakePlayer(string name, int? delay) => (Name, Delay) = (name, delay);
	public string Name { get; }
	public int? Delay { get; set; }
	public bool Open { get; set; }
	/// <summary>How many times its settings were written.</summary>
	public int Writes { get; private set; }
	/// <summary>Thrown as its settings are written, as by a file that cannot be written; null while they can be.</summary>
	public Exception? Refusal { get; set; }

	public (bool Done, string Message) Set(int delay)
	{
		if (Refusal is not null)
			throw Refusal;
		if (Open)
			return (false, $"{Name} is open: close it and try again.");
		Delay = delay;
		Writes++;
		return (true, delay == 0 ? $"{Name}: reset to 0 ms." : $"{Name}: {delay} ms.");
	}
}

/// <summary>A phone’s page: reads what it is sent, and reports every half a second that it plays.</summary>
internal sealed class Ear : IDisposable
{
	private readonly TestBrowser _browser;
	private readonly Timer _reports;
	private readonly object _lock = new();

	public Ear(TestBrowser browser)
	{
		_browser = browser;
		var client = (System.Net.Sockets.TcpClient)typeof(TestBrowser).GetField("_client", Stage.Any)!.GetValue(browser)!;
		client.ReceiveTimeout = 0;
		new Thread(Read) { IsBackground = true }.Start();
		_reports = new Timer(_ => Report(), null, 0, 500);
	}

	public string Id => _browser.Id;
	public List<(uint Place, bool Start, short First)> Packets { get; } = new();
	public List<(bool Enabled, int Delay)> Configs { get; } = new();
	public volatile bool Ended;
	/// <summary>Whether the page says that it plays.</summary>
	public volatile bool Playing = true;

	public int Count { get { lock (Packets) return Packets.Count; } }

	private void Report()
	{
		try { lock (_lock) if (!Ended) _browser.SendStatus(80, 0, Playing); }
		catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException) { }
	}

	private void Read()
	{
		try
		{
			while (true)
			{
				var message = _browser.ReceiveSealed();
				lock (Packets)
				{
					if (message[0] == ListenerSession.AudioMessage)
						Packets.Add((BitConverter.ToUInt32(message, 2), (message[1] & ListenerSession.StartFlag) != 0, BitConverter.ToInt16(message, ListenerSession.AudioHead)));
					else if (message[0] == ListenerSession.ConfigMessage)
						Configs.Add((message[7] == 1, message[5] | message[6] << 8));
				}
			}
		}
		catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is NullReferenceException)
		{
			// The connection ended.
		}
		Ended = true;
	}

	public void Dispose()
	{
		Ended = true;
		_reports.Dispose();
		lock (_lock)
			_browser.Dispose();
	}
}

/// <summary>Audio Mirror’s window without its constructor: everything that would touch this PC’s devices or players is made up.</summary>
internal sealed class Stage : IDisposable
{
	public const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;

	public static readonly Dictionary<string, string> Names = new()
	{
		["source"] = "Headphones (Wired USB Audio Adapter)",
		["buds"] = "Headphones (Bluetooth Earbuds 2)",
		["slow"] = "Headphones (Old Bluetooth)",
		["dongle"] = "Headset Earphone (BT Dongle)",
		["monitor"] = "Speakers (Monitor)",
	};

	/// <summary>What the test’s checks found, in order: ok, or WRONG with what was wanted.</summary>
	private static readonly List<string> Found = new();

	/// <summary>How many of the test’s checks found something else than wanted.</summary>
	public static int Wrong { get; private set; }

	/// <summary>Starts the report of a test.</summary>
	public static void Begin()
	{
		Found.Clear();
		Wrong = 0;
	}

	/// <summary>The report: every check, and the notes between.</summary>
	public static string Findings => string.Join(Environment.NewLine, Found);

	/// <summary>The checks that found something else than wanted.</summary>
	public static string WrongFindings => string.Join(Environment.NewLine, Found.Where(f => f.StartsWith("WRONG")));

	/// <summary>A note in the report, such as the part of the test that follows.</summary>
	public static void Note(string text) => Found.Add(text);

	private int _read;

	public Stage(string folder, int? vlc = -598, int? mpc = -598, int? mpv = null, Action<AppSettings>? prepare = null)
	{
		(Vlc, Mpc, Mpv) = (new("VLC", vlc), new("MPC-HC", mpc), new("mpv", mpv));
		var file = Path.Combine(folder, "Settings.xml");
		if (AppSettings.DefaultPath != file)
			throw new InvalidOperationException("The settings still go to the user’s folder: stopped.");
		File.Delete(file);
		Settings = new AppSettings { KeepLog = true, Listeners = { Enabled = true, Port = 28765 + new Random().Next(1000) } };
		prepare?.Invoke(Settings);
		Window = (MainWindow)FormatterServices.GetUninitializedObject(typeof(MainWindow));
		typeof(Window).GetConstructor(System.Type.EmptyTypes)!.Invoke(Window, null);
		Set("_items", Items);
		Set("_volumeChanges", new HashSet<DeviceItem>());
		Set("_devices", new List<PlaybackDevice>());
		// As the constructor makes it.
		var typing = new DispatcherTimer(DispatcherPriority.Background, Dispatcher.CurrentDispatcher) { Interval = TimeSpan.FromSeconds(1) };
		typing.Tick += (s, e) => Call("UseTyped");
		Set("_typingTimer", typing);
		foreach (var timer in new[] { "_statusTimer", "_deviceTimer", "_volumeTimer", "_networkTimer" })
			Set(timer, new DispatcherTimer());
		Set("_settings", Settings);
		// The log’s files too go to the test run’s folder.
		Logs = Path.Combine(folder, "Logs");
		Files = new LogFiles(Settings, Logs);
		Set("_logFiles", Files);
		Window.InitializeComponent();
		Window.Title = "Jocys.com Audio Mirror (check)";
		Set("_textScale", (1.0, 1.0));
		Call("FitText");
		Set("_players", new[]
		{
			Player(Vlc, Window.VlcButton, Window.VlcDelayBox),
			Player(Mpc, Window.MpcButton, Window.MpcDelayBox),
			Player(Mpv, Window.MpvButton, Window.MpvDelayBox),
		});
		Set("_awaited", new List<VideoPlayer>());
		Call("AddHelp");
		Window.DevicesGrid.ItemsSource = Items;
		Set("_loading", true);
		Call("InitLog");
		Window.AutoConfigureCheckBox.IsChecked = Settings.AutoConfigure;
		Call("ShowPlayerDelay");
		Set("_loading", false);
		var windows = new FakeWindows();
		windows.Connected.UnionWith(Names.Keys);
		windows.Choose(DefaultKind.Playback, "source");
		Set("_defaults", new DefaultDevices(Settings, windows, () => { }));
		// Choosing a source would read this PC’s own devices after it: it must never get there.
		windows.BeforeChange = () => throw new InvalidOperationException("The check would choose a source: stopped.");
		Audio = new SimulatedAudio("source", "buds", "slow", "dongle", "monitor");
		Engine = new MirrorEngine("source", Array.Empty<TargetConfig>(), null, Audio.GetDevice);
		Set("_engine", Engine);
		Hub = new ListenerHub(Settings.Listeners);
		// As ApplyListenerSettings does, but on this PC’s loopback address only.
		Hub.Paired += (s, session) => Window.Dispatcher.BeginInvoke(new Action(() => Call("KeepPaired", session)));
		Hub.Joined += (s, session) => Window.Dispatcher.BeginInvoke(new Action(() => Call("AddListener", session)));
		Hub.Left += (s, session) => Window.Dispatcher.BeginInvoke(new Action(() => Call("RemoveListener", session)));
		Hub.Start(IPAddress.Loopback);
		Set("_listenerHub", Hub);
		Window.WindowStartupLocation = WindowStartupLocation.Manual;
		(Window.Left, Window.Top, Window.ShowInTaskbar) = (0, 0, false);

		static VideoPlayer Player(FakePlayer p, Button button, TextBox box)
			=> new(p.Name, button, box, () => null, () => p.Delay is not null, () => p.Open, () => p.Delay, p.Set);
	}

	/// <summary>The window was closed, which ended the copying and the listening too.</summary>
	public bool Closed { get; private set; }

	/// <summary>Closes the window, as the user does.</summary>
	public void Close()
	{
		Closed = true;
		Window.Close();
	}

	public MainWindow Window { get; }
	public ObservableCollection<DeviceItem> Items { get; } = new();
	public AppSettings Settings { get; }
	public FakePlayer Vlc { get; }
	public FakePlayer Mpc { get; }
	public FakePlayer Mpv { get; }
	public SimulatedAudio Audio { get; }
	public MirrorEngine Engine { get; }
	public ListenerHub Hub { get; }
	public string Logs { get; }
	public LogFiles Files { get; }

	/// <summary>As the window opens: the devices, the window on the screen, and the first look at the players.</summary>
	public void Open(params string[] ids)
	{
		Devices(ids);
		Call("UpdateCopying");
		Window.Show();
		Window.Activate();
		Pump();
		Call("QueueAutoConfigure");
		Pump();
	}

	/// <summary>What CheckDevices does once Windows lists other devices than before.</summary>
	public void Change(params string[] ids)
	{
		var known = ((IEnumerable<PlaybackDevice>)Get("_devices")!).Select(d => d.Id).ToList();
		Devices(ids);
		Call("UpdateCopying");
		if (ids.Any(id => !known.Contains(id)))
			Call("QueueAutoConfigure");
		Pump();
	}

	private void Devices(string[] ids)
		=> Call("LoadDevices", ids.Select(id => new PlaybackDevice(id, Names[id], id == "source", null)).ToList());

	public DeviceItem Row(string id) => Items.Single(i => i.DeviceId == id);

	/// <param name="from">The phone’s address: from one address, Audio Mirror takes only a few connections.</param>
	public Ear Join(Device device, string from = "127.0.0.1")
	{
		if (!Settings.Listeners.Known.Any(k => k.Id == device.ListenerId))
			using (var pairing = TestBrowser.Connect(Hub, from: from))
				Assert.IsTrue(pairing.Prove(device, ListenerProof.OneTimeCode, TestBrowser.CodeOf(Hub), Hub.Fingerprint));
		var browser = TestBrowser.Connect(Hub, from: from);
		Assert.IsTrue(browser.Prove(device, ListenerProof.OwnKey, "", Hub.Fingerprint));
		var ear = new Ear(browser);
		PumpUntil(() => Items.Any(i => i.DeviceId == device.ListenerId && !i.IsAway), "the listener’s row");
		return ear;
	}

	/// <summary>The phone’s page closes: its row stays, greyed, while the phone may listen.</summary>
	public void Leave(Ear ear)
	{
		var id = ear.Id;
		ear.Dispose();
		PumpUntil(() => Items.All(i => i.DeviceId != id || i.IsAway), "the listener to leave");
	}

	private bool _mouseIn;

	/// <summary>Moves the mouse to a part of the window, as Windows would tell the window: nothing else knows of it.</summary>
	public void MouseTo(FrameworkElement part, double across = 0.5)
	{
		var at = part.TranslatePoint(new Point(part.ActualWidth * across, part.ActualHeight / 2), (UIElement)PresentationSource.FromVisual(Window).RootVisual);
		ReportMouse(_mouseIn ? "AbsoluteMove" : "AbsoluteMove, Activate", at);
		_mouseIn = true;
		Wait(0.5);
	}

	private void ReportMouse(string actions, Point at)
	{
		var core = typeof(InputManager).Assembly;
		var report = Activator.CreateInstance(core.GetType("System.Windows.Input.RawMouseInputReport"), Any, null, new object[]
		{
			Enum.Parse(core.GetType("System.Windows.Input.InputMode"), "Foreground"), Environment.TickCount, PresentationSource.FromVisual(Window),
			Enum.Parse(core.GetType("System.Windows.Input.RawMouseActions"), actions), (int)Math.Round(at.X), (int)Math.Round(at.Y), 0, IntPtr.Zero,
		}, null);
		var args = (InputEventArgs)Activator.CreateInstance(core.GetType("System.Windows.Input.InputReportEventArgs"), Any, null,
			new[] { InputManager.Current.PrimaryMouseDevice, report }, null);
		args.RoutedEvent = (RoutedEvent)typeof(InputManager).GetField("PreviewInputReportEvent", Any)!.GetValue(null);
		InputManager.Current.ProcessInput(args);
	}

	public static void Wait(double seconds)
	{
		for (var clock = System.Diagnostics.Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < seconds; Thread.Sleep(5))
			Pump();
	}

	/// <summary>Shows what the copies are doing, as the window does again and again, until something is so.</summary>
	public void See(Func<bool> condition, string what) => PumpUntil(() =>
	{
		ShowStatus();
		return condition();
	}, what);

	/// <summary>Shows what the copies and listeners are doing, and gives a listener that runs out of sound a longer delay.</summary>
	public void ShowStatus()
	{
		Call("ShowStatus");
		Call("LengthenDelays", new object[] { Hub.GetStatus() });
	}

	public DataGridCell Cell(string id, string column) => Descendants(Window.DevicesGrid).OfType<DataGridCell>()
		.Single(c => c.DataContext == Items.Single(i => i.DeviceId == id) && (string)c.Column.Header == column);

	/// <summary>The icon after a row’s name, or null.</summary>
	public ContentControl? Icon(string id) => Descendants(Cell(id, "Device")).OfType<ContentControl>().SingleOrDefault(c => c.Content is Viewbox && c.IsVisible);

	/// <summary>The icons after the names.</summary>
	public string IconsShown() => string.Join(", ", Items.Where(i => Icon(i.DeviceId) is not null)
		.Select(i => $"{(i.IsListener ? "phone" : i.DeviceId)} {NameOf(Icon(i.DeviceId)!)}"));

	/// <summary>What the info panel shows: its icon, title and text.</summary>
	public string Panel() => $"{NameOf(Window.InfoPanel.LeftIcon)}: {Window.InfoPanel.HeadLabel.Content}: {Window.InfoPanel.BodyLabel.Text}";

	private static string NameOf(ContentControl icon) => new[] { Icons.Icon_Error, Icons.Icon_Warning, Icons.Icon_Information }
		.Single(i => Equals(((Viewbox)Icons.Current[i]).Tag, ((Viewbox)icon.Content).Tag)).Substring(5).ToLowerInvariant();

	public static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
	{
		for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
		{
			var child = VisualTreeHelper.GetChild(parent, i);
			yield return child;
			foreach (var inner in Descendants(child))
				yield return inner;
		}
	}

	/// <summary>The delay each copy has in the sound itself, and the last one that each phone was told.</summary>
	public string Heard(params Ear[] ears) => string.Join(", ", ((TargetConfig[])typeof(MirrorEngine).GetField("_targets", Any)!.GetValue(Engine)!)
		.Select(t => $"{t.DeviceId} {t.DelayMilliseconds}").Concat(ears.Select(e => { lock (e.Packets) return $"phone {e.Configs.Last().Delay}"; })));

	/// <summary>The delay in use, by the settings and by their file.</summary>
	public string Used()
	{
		var saved = AppSettings.Load(AppSettings.DefaultPath);
		return $"{Show(Settings)} saved {Show(saved)}";

		static string Show(AppSettings s) => $"{s.PlayerDelay?.ToString() ?? "none"}{(s.PlayerDelayFixed ? " fixed" : "")}";
	}

	/// <summary>The box of a row’s Lag or Delay.</summary>
	public TextBox Box(string id, string column) => Descendants(Cell(id, column + " (ms)")).OfType<TextBox>().Single();

	/// <summary>A row’s lag and delay as the row has them, then as the settings’ file has them.</summary>
	public string Numbers(string id)
	{
		var (row, saved) = (Row(id), AppSettings.Load(AppSettings.DefaultPath).GetDevice(id));
		return $"{Show(row.LagMilliseconds)}/{row.DelayMilliseconds} saved {Show(saved.LagMilliseconds)}/{saved.DelayMilliseconds}";

		static string Show(int? lag) => lag?.ToString() ?? "none";
	}

	/// <summary>Goes to something else, as a click there does.</summary>
	public void GoTo(UIElement element)
	{
		Keyboard.Focus(element);
		Assert.IsTrue(element.IsKeyboardFocused, "It has the keyboard.");
		Pump();
	}

	/// <summary>Types in a box, the delay’s when none is named, key by key, at its end or over all of it.</summary>
	public void Keys(string text, bool over = true, Action? each = null, TextBox? into = null)
	{
		var box = into ?? Window.PlayerDelayBox;
		Keyboard.Focus(box);
		Assert.IsTrue(box.IsKeyboardFocused, "The box has the keyboard.");
		if (over)
			box.SelectAll();
		else
			box.Select(box.Text.Length, 0);
		foreach (var letter in text)
		{
			TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, box, letter.ToString()));
			Pump();
			each?.Invoke();
		}
	}

	/// <summary>Types in the delay’s box, where the keyboard is then.</summary>
	public void Type(string text)
	{
		var box = Window.PlayerDelayBox;
		Keyboard.Focus(box);
		Assert.IsTrue(box.IsKeyboardFocused, "The box has the keyboard.");
		box.Text = text;
	}

	/// <summary>Types a letter wherever the keyboard is, as it is or with Alt.</summary>
	public static void Letter(string letter, bool alt = false)
	{
		var typed = new TextComposition(InputManager.Current, Keyboard.FocusedElement, letter);
		if (alt)
			typeof(TextComposition).GetMethod("MakeSystem", Any)!.Invoke(typed, null);
		TextCompositionManager.StartComposition(typed);
		Pump();
	}

	/// <summary>Ticks a check box or clears it, as a screen reader does: without a click.</summary>
	public static void Toggle(CheckBox box)
	{
		((IToggleProvider)new CheckBoxAutomationPeer(box).GetPattern(PatternInterface.Toggle)).Toggle();
		Pump();
	}

	/// <summary>The parts of the window that are animated now: WPF draws the window at every refresh of the screen for one.</summary>
	public string Animated() => string.Join(", ", Descendants(Window).OfType<FrameworkElement>()
		.Where(e => e.HasAnimatedProperties || e.RenderTransform is { HasAnimatedProperties: true })
		.Select(e => e.Name.Length > 0 ? e.Name : e.GetType().Name));

	/// <summary>Presses a key wherever the keyboard is.</summary>
	/// <param name="window">The window it is in, when not the main one.</param>
	public void Press(Key key, Window? window = null)
	{
		var source = PresentationSource.FromVisual(window ?? Window);
		InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
		Pump();
	}

	/// <summary>A click with the mouse: the button takes the focus first.</summary>
	public void Click(ButtonBase button)
	{
		Keyboard.Focus(button);
		Assert.IsTrue(button.IsKeyboardFocused, "The button has the keyboard.");
		Use(button);
	}

	/// <summary>What the drop-down after Auto configure says.</summary>
	public string Basis => (string)((ComboBoxItem)Window.DelayBasisBox.SelectedItem).Content;

	/// <summary>Chooses in that drop-down, which has the keyboard then.</summary>
	public void Choose(bool isFixed)
	{
		Keyboard.Focus(Window.DelayBasisBox);
		Assert.IsTrue(Window.DelayBasisBox.IsKeyboardFocused, "The drop-down has the keyboard.");
		Window.DelayBasisBox.SelectedIndex = isFixed ? 1 : 0;
		Pump();
	}

	/// <summary>Alt and the button’s letter: the focus stays where it is.</summary>
	public void Use(ButtonBase button)
	{
		if (button is CheckBox box)
			box.IsChecked = box.IsChecked != true;
		else
			button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
		Pump();
	}

	/// <summary>What the window’s timer does, for this long.</summary>
	public void Keep(double seconds)
	{
		for (var clock = System.Diagnostics.Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < seconds; Wait(0.25))
			Changes();
	}

	/// <summary>What the window’s timer does, once.</summary>
	public void Changes()
	{
		ShowStatus();
		Call("LogChanges");
		Pump();
	}

	/// <summary>Has the window say something.</summary>
	public void Tell(MessageBoxImage image, string message)
	{
		typeof(MainWindow).GetMethod("Tell", Any, null, new[] { typeof(MessageBoxImage), typeof(string) }, null)!.Invoke(Window, new object[] { image, message });
		Pump();
	}

	/// <summary>The colour of the dot before a tab’s name, the Log tab’s when none is named.</summary>
	public string Dot(System.Windows.Shapes.Shape? dot = null)
	{
		Pump();
		var fill = (dot ?? Window.LogDot).Fill;
		return new[] { ("ColorInactive", "grey"), ("ColorRecord", "red"), ("ColorOver", "yellow"), ("ColorActive", "green") }
			.Where(c => Window.FindResource(c.Item1) is SolidColorBrush b && b.Color == ((SolidColorBrush)fill).Color)
			.Select(c => c.Item2).SingleOrDefault() ?? fill.ToString();
	}

	/// <summary>What the window’s constructor puts on the Options tab.</summary>
	public void ShowOptions()
	{
		Set("_loading", true);
		Call("InitOptions");
		Set("_loading", false);
	}

	/// <summary>The texts in view that are cut short; a device’s name may be, and ends in dots then.</summary>
	public string CutTexts() => string.Join(", ", Descendants(Window).OfType<TextBlock>()
		.Where(t => t.IsVisible && t.Text.Trim().Length > 0 && t.TextWrapping == TextWrapping.NoWrap && t.TextTrimming == TextTrimming.None
			&& (MainWindow.IsCutShort(t) || LayoutInformation.GetLayoutClip(t) is not null))
		.Select(t => t.Text));

	/// <summary>Goes to a tab, as a click on it does.</summary>
	public void Tab(string name)
	{
		var tabs = Descendants(Window).OfType<TabControl>().First();
		tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => (System.Windows.Automation.AutomationProperties.GetName(t) is { Length: > 0 } n ? n : t.Header as string) == name);
		Wait(0.1);
	}

	/// <summary>A whole click on a check box, with all that its button does.</summary>
	public void ClickWhole(CheckBox box)
	{
		Assert.IsTrue(box.IsVisible && box.IsEnabled, "The check box can be clicked.");
		typeof(ButtonBase).GetMethod("OnClick", Any)!.Invoke(box, null);
		Pump();
	}

	/// <summary>The info panel’s text without the time that an error starts with.</summary>
	public string PanelWithoutTime() => System.Text.RegularExpressions.Regex.Replace(Panel(), @"\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\s+", "");

	/// <summary>What the window has said since the last time.</summary>
	public string Said()
	{
		Pump();
		var log = Window.LogPanel.LogBox.Text;
		var fresh = log.Substring(Math.Min(_read, log.Length));
		_read = log.Length;
		return string.Join(" | ", fresh.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 21).Select(l => l.Substring(21)));
	}

	public string Colour(TextBox box)
	{
		if (box.ReadLocalValue(Control.BackgroundProperty) == DependencyProperty.UnsetValue)
			return "none";
		var colour = ((SolidColorBrush)box.Background).Color;
		return new[] { ("ColorActive", "green"), ("ColorOver", "yellow"), ("ColorRecord", "red") }
			.Where(c => ((SolidColorBrush)box.FindResource(c.Item1)).Color == colour).Select(c => c.Item2).SingleOrDefault() ?? colour.ToString();
	}

	/// <summary>The four boxes: what each shows, and its colour.</summary>
	public string Boxes() => string.Join(", ", new[] { Window.PlayerDelayBox, Window.VlcDelayBox, Window.MpcDelayBox, Window.MpvDelayBox }
		.Select(b => $"{(b.Text.Length == 0 ? "empty" : b.Text)} {Colour(b)}"));

	/// <summary>The rows that play: delay, and Sync with its colour.</summary>
	public string Rows() => string.Join(", ", Items.Where(i => i.Status != DeviceStatus.Disabled && !i.IsAway).Select(i =>
		$"{(i.IsListener ? "phone" : i.DeviceId)} {i.DelayMilliseconds}/{(i.Sync.Length == 0 ? "empty" : i.Sync)} {(i.InSync is { } ok ? ok ? "green" : "red" : "none")}"));

	public void Is(string expected, string actual, string what)
	{
		if (expected == actual)
		{
			Note($"ok     {what}: {actual}");
			return;
		}
		Wrong++;
		Note($"WRONG  {what}:\n         is     {actual}\n         wanted {expected}");
	}

	public void Holds(bool ok, string what) => Report(ok, what);

	public static void Report(bool ok, string what)
	{
		if (!ok)
			Wrong++;
		Note($"{(ok ? "ok    " : "WRONG ")} {what}");
	}

	public object? Get(string field) => Field(field).GetValue(Window);

	public void Set(string field, object value) => Field(field).SetValue(Window, value);

	private static FieldInfo Field(string name) => typeof(MainWindow).GetField(name, Any) ?? throw new MissingFieldException(name);

	public object? Call(string method, params object[] arguments)
	{
		try
		{
			var called = typeof(MainWindow).GetMethod(method, Any) ?? throw new MissingMethodException(method);
			return called.Invoke(Window, arguments.Concat(called.GetParameters().Skip(arguments.Length).Select(p => p.DefaultValue)).ToArray());
		}
		catch (TargetInvocationException ex)
		{
			System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException!).Throw();
			throw;
		}
	}

	/// <summary>Does everything that waits for the window’s thread.</summary>
	public static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

	public static void PumpUntil(Func<bool> condition, string what)
	{
		var end = DateTime.UtcNow.AddSeconds(10);
		while (!condition())
		{
			if (DateTime.UtcNow > end)
				throw new TimeoutException($"Waited too long for {what}.");
			Pump();
			Thread.Sleep(1);
		}
	}

	public void Dispose()
	{
		Hub.Dispose();
		// The listeners’ rows go a little later: what that saves must not land in the next stage’s file.
		if (!Closed)
			PumpUntil(() => Items.All(i => !i.IsListener || i.IsAway), "the listeners to leave");
		Pump();
		// Closed, or without a source, the window ended the copying itself.
		(Get("_engine") as MirrorEngine)?.Dispose();
		Audio.Dispose();
		// Left there, the mouse would be on the same place of the next stage’s window.
		if (_mouseIn && !Closed)
			ReportMouse("Deactivate", default);
		Window.Hide();
	}
}
