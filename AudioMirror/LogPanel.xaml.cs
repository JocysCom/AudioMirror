using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using JocysCom.ClassLibrary.Controls;

namespace JocysCom.AudioMirror;

/// <summary>
/// The Log tab: what happened, in plain words, for finding out why something goes wrong, to select and copy. It is off until the
/// user keeps a log. <see cref="LogFiles"/> saves it, if the user wants files too, and whenever an error ends the program. What could
/// help someone get in is left out.
/// </summary>
public partial class LogPanel : UserControl
{
	/// <summary>The most characters shown, about a thousand lines: the oldest lines go first.</summary>
	internal const int MostCharacters = 100_000;

	/// <summary>
	/// How long a device’s error lasts before it is news. One that is unplugged fails for a moment before it leaves the list, and
	/// one that Windows changes fails until it is opened again.
	/// </summary>
	internal static readonly TimeSpan LastingError = TimeSpan.FromSeconds(5);

	/// <summary>The state of a device that left the list, and of a listener that is away.</summary>
	private const string Disconnected = "disconnected";

	/// <summary>A link can hold a one-time code.</summary>
	private static readonly Regex Link = new(@"\b[a-z]+://\S+", RegexOptions.IgnoreCase);

	/// <summary>The end of a listener’s name: “Android (Chrome) at 192.168.1.35”.</summary>
	private static readonly Regex AtAddress = new(@" at \d{1,3}(\.\d{1,3}){3}\b");

	/// <summary>Not the program’s own version after its name, nor that of a part of it in an error: “Version=4.0.0.0”.</summary>
	private static readonly Regex Address = new(@"(?<!Audio Mirror |Version=)\b\d{1,3}(\.\d{1,3}){3}\b(:\d+)?");

	/// <summary>The user’s folder, which names the Windows account, as in an error about a file there.</summary>
	private static readonly Regex UserFolder = new(
		Regex.Escape(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) + @"|\b[a-z]:\\Users\\[^\\]+", RegexOptions.IgnoreCase);

	/// <summary>The last note of each device, listener and the like, by ID.</summary>
	private readonly Dictionary<string, Noted> _noted = new();

	private AppSettings? _settings;
	private LogFiles? _files;

	public LogPanel()
	{
		InitializeComponent();
		IsVisibleChanged += (s, e) =>
		{
			if (IsVisible)
			{
				// Opened, it shows the latest lines. Before its first time, the text box has nothing yet to scroll.
				LogBox.ApplyTemplate();
				LogBox.ScrollToEnd();
			}
			else
				// The user has seen this tab, and goes to another or hides the window.
				SetNewError(null);
		};
	}

	/// <summary>The user switched the log or its files on or off, or chose another folder: the window saves the settings.</summary>
	internal event EventHandler? SettingsChanged;

	/// <summary>The user asked to see the folder of the log’s files.</summary>
	internal event EventHandler? OpenRequested;

	/// <summary><see cref="NewError"/> is another, or there is none any more.</summary>
	internal event EventHandler? NewErrorChanged;

	/// <summary>The last error noted, with its time; null once the user has seen this tab or cleared the log.</summary>
	internal string? NewError { get; private set; }

	/// <summary>Whether what happens is noted.</summary>
	internal bool Keep
	{
		get => KeepCheckBox.IsChecked == true;
		set => KeepCheckBox.IsChecked = value;
	}

	/// <summary>Gives each control its hover help.</summary>
	internal void AddHelp(InfoHelpProvider help)
	{
		help.Add("Keep a log", "Notes what happens, to help find out why something goes wrong: messages, problems, and "
			+ "devices and listeners that come, go or change. Off, nothing is noted or saved, not even a crash.", KeepCheckBox);
		help.Add("Save the log to files", "Adds the log to text files, one a day, such as AudioMirror_2026-12-17.txt: what "
			+ "it shows now and each later line. A crash always gets a file of its own, with the log up to it and the error.",
			SaveCheckBox);
		help.Add("Folder of the log’s files", "Press ‘Browse’ to choose another. The files saved so far stay where they are.", FolderBox);
		help.Add("Browse", "Chooses another folder for the log’s files. Those saved so far stay where they are.", BrowseButton);
		help.Add("Open folder", "Shows the log’s files in File Explorer, for example to send one with a report of a problem.",
			OpenButton);
		help.Add("Log", "Select text and press Ctrl+C to copy it, for example into a report of a problem. Ctrl+A selects it all.",
			LogBox);
		help.Add("Clear", "Empties the log shown here for good. Its files stay: delete those you do not need in their folder.",
			ClearButton);
	}

	/// <summary>Shows whether a log is kept and saved, and where, and changes these settings as the user does.</summary>
	internal void Show(AppSettings settings, LogFiles files)
	{
		Keep = settings.KeepLog;
		SaveCheckBox.IsChecked = settings.SaveLog;
		FolderBox.Text = files.Folder;
		// Last: a change from here on is the user’s.
		(_settings, _files) = (settings, files);
	}

	/// <summary>Notes what happened, with the time, while the user keeps a log. Called on the window’s thread only.</summary>
	/// <param name="image">The icon the user is told it with. An error is news until the user has seen this tab.</param>
	internal void Add(string text, MessageBoxImage image = MessageBoxImage.None)
	{
		if (Note(text, image) is { } note && image == MessageBoxImage.Error)
			SetNewError(note);
	}

	/// <returns>The note with its time, or null while the user keeps no log.</returns>
	private string? Note(string text, MessageBoxImage image)
	{
		if (!Keep)
			return null;
		// While the user reads further up, the text stays where it is.
		var atEnd = LogBox.VerticalOffset + LogBox.ViewportHeight >= LogBox.ExtentHeight - 1;
		var now = DateTime.Now;
		var time = LogFiles.Stamp(now);
		text = Clean(text);
		// A word in place of the icon, for a search to find.
		var word = image switch
		{
			MessageBoxImage.Error => "Error: ",
			MessageBoxImage.Warning => "Warning: ",
			_ => "",
		};
		var line = $"{time}  {word}{text}";
		_files?.Add(now, line);
		LogBox.AppendText($"{(LogBox.Text.Length == 0 ? "" : Environment.NewLine)}{line}");
		// A quarter goes at once, so that this happens rarely.
		if (LogBox.Text.Length > MostCharacters)
			LogBox.Text = LogBox.Text.Substring(LogBox.Text.IndexOf('\n', MostCharacters / 4) + 1);
		if (atEnd)
			LogBox.ScrollToEnd();
		return $"{time}  {text}";
	}

	/// <summary>Notes the start of the log, or of another file of it. How things are then follows with the next changes.</summary>
	internal void Start(string heading)
	{
		_noted.Clear();
		Add(heading);
	}

	/// <summary>Notes what came, changed or went since the last call, while the user keeps a log.</summary>
	/// <param name="now">What there is now: each one’s ID, its name, its state in words, and the icon of the problem in it.</param>
	/// <param name="time">The time now, to tell how long an error lasts.</param>
	internal void AddChanges(IEnumerable<(string Id, string Name, string State, MessageBoxImage Image)> now, DateTime time)
	{
		if (!Keep)
		{
			// Switched on again, the log starts with how things are then.
			_noted.Clear();
			return;
		}
		var gone = new HashSet<string>(_noted.Keys);
		foreach (var (id, name, state, image) in now)
		{
			gone.Remove(id);
			if (!_noted.TryGetValue(id, out var last) || last.State != state)
			{
				var note = Note($"{name}: {state}", image);
				_noted[id] = new() { Name = name, State = state, Error = image == MessageBoxImage.Error ? note : null, Since = time };
			}
			else if (last.Error is not null && time - last.Since >= LastingError)
			{
				SetNewError(last.Error);
				last.Error = null;
			}
		}
		foreach (var id in gone)
		{
			// A listener that is away was noted as disconnected when it left.
			if (_noted[id].State != Disconnected)
				Note($"{_noted[id].Name}: {Disconnected}", MessageBoxImage.None);
			_noted.Remove(id);
		}
	}

	/// <summary>Shows a crash’s file above what was noted since: the log up to the crash, and the error.</summary>
	internal void ShowCrash(string text)
	{
		LogBox.Text = $"{text.TrimEnd()}{Environment.NewLine}{Environment.NewLine}{LogBox.Text}";
		LogBox.ScrollToEnd();
	}

	/// <summary>
	/// A device or listener in words, as its row shows it: while it is to play, also its lag, its delay and what keeps it from
	/// playing. A listener that is away is disconnected.
	/// </summary>
	internal static string Describe(DeviceItem item)
	{
		if (item.IsAway)
			return Disconnected;
		if (item.Status == DeviceStatus.Disabled)
			return "Disabled";
		var text = item.Status == DeviceStatus.Silent ? "Source (∅)" : item.Status.ToString();
		if (item.LagMilliseconds is { } lag)
			text += $", lag {lag} ms";
		if (!item.IsSource)
			text += $", delay {item.DelayMilliseconds} ms";
		if (item.Muted)
			text += ", muted";
		return item.HasProblem ? $"{text}. {item.Problem}" : text;
	}

	/// <summary>The text on one line, without what could help someone get in or names the Windows account.</summary>
	internal static string Clean(string text)
	{
		text = Link.Replace(text, "(link)");
		text = Address.Replace(AtAddress.Replace(text, ""), "(address)");
		text = UserFolder.Replace(text, "%USERPROFILE%");
		// The no-break spaces of the window’s texts too: a search for “180 ms” finds it.
		return Regex.Replace(text, @"\s+", " ");
	}

	private void SetNewError(string? error)
	{
		if (NewError == error)
			return;
		NewError = error;
		NewErrorChanged?.Invoke(this, EventArgs.Empty);
	}

	private void CheckBox_Changed(object sender, RoutedEventArgs e)
	{
		if (_settings is null)
			return;
		(_settings.KeepLog, _settings.SaveLog) = (Keep, SaveCheckBox.IsChecked == true);
		SettingsChanged?.Invoke(this, EventArgs.Empty);
	}

	private void BrowseButton_Click(object sender, RoutedEventArgs e)
	{
		if (_settings is null || _files is null
			|| FolderDialog.Show(Window.GetWindow(this)!, "Folder for the log’s files", _files.Folder) is not { } folder)
			return;
		_settings.LogFolder = folder;
		FolderBox.Text = _files.Folder;
		SettingsChanged?.Invoke(this, EventArgs.Empty);
	}

	private void OpenButton_Click(object sender, RoutedEventArgs e) => OpenRequested?.Invoke(this, EventArgs.Empty);

	private void ClearButton_Click(object sender, RoutedEventArgs e)
	{
		LogBox.Clear();
		_files?.Clear();
		SetNewError(null);
	}

	/// <summary>The last note of a device, listener or the like.</summary>
	private sealed class Noted
	{
		public string Name { get; set; } = "";

		public string State { get; set; } = "";

		/// <summary>The note, while it has an error that is not news yet.</summary>
		public string? Error { get; set; }

		public DateTime Since { get; set; }
	}
}
