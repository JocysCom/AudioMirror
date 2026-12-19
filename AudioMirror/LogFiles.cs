using System.Globalization;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Windows;

namespace JocysCom.AudioMirror;

/// <summary>
/// The log’s files, in plain text: it opens anywhere, and each line is whole whatever comes after it. While the user wants the log
/// saved, its lines go to one file a day. A crash gets a file of its own, with the log up to it and the error.
/// </summary>
internal sealed class LogFiles
{
	/// <summary>The most lines kept, for a crash’s file, and for the day’s while its folder cannot be written: the oldest go first.</summary>
	internal const int MostLines = 2000;

	private const string NameStart = "AudioMirror_";
	private const string CrashEnd = "_Crash.txt";

	/// <summary>How long a folder that could not be written is left alone.</summary>
	private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(10);

	/// <summary>The longest the program’s end waits for a folder, such as one on a network that is away.</summary>
	private static readonly TimeSpan MostWait = TimeSpan.FromSeconds(3);

	private readonly AppSettings _settings;
	private readonly string _defaultFolder;

	/// <summary>The log’s latest lines, the oldest first. Locked while used, as an error can end the program on any thread.</summary>
	private readonly List<Line> _lines = new();

	/// <summary>Held while lines are written: they go in order, each once.</summary>
	private readonly object _writeLock = new();
	private Task<(string Folder, string? Problem)>? _writing;

	/// <summary>The folder that could not be written the last time, which the user knows; null while there is none.</summary>
	private string? _failedFolder;
	private DateTime _retryAt;
	private int _crashed;

	/// <param name="defaultFolder">The folder while the user has chosen none; null for the one beside the settings.</param>
	public LogFiles(AppSettings settings, string? defaultFolder = null)
	{
		_settings = settings;
		_defaultFolder = defaultFolder ?? Path.Combine(AppSettings.DefaultFolder, "Logs");
	}

	/// <summary>Which Audio Mirror it is, on which Windows: what the log and each of its files start with.</summary>
	internal static string Heading { get; } = $"{MainWindow.AppTitle}, {RuntimeInformation.OSDescription.Trim()}";

	/// <summary>The folder of the files: the user’s choice, or the default.</summary>
	public string Folder => string.IsNullOrEmpty(_settings.LogFolder) ? _defaultFolder : _settings.LogFolder!;

	/// <summary>The file that a line noted now goes to, or null while the log is not saved.</summary>
	public string? CurrentFile => _settings is { KeepLog: true, SaveLog: true } ? GetDayFile(Folder, DateTime.Today) : null;

	/// <summary>The time as each line starts with it, the same in every language and sorted by it.</summary>
	internal static string Stamp(DateTime time) => time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

	private static string GetDayFile(string folder, DateTime day)
		=> Path.Combine(folder, $"{NameStart}{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.txt");

	#region Days

	/// <summary>Takes a line of the log, with its time in it.</summary>
	public void Add(DateTime time, string text)
	{
		lock (_lines)
		{
			_lines.Add(new(time, text));
			// A quarter goes at once, so that this happens rarely.
			if (_lines.Count > MostLines)
				_lines.RemoveRange(0, MostLines / 4);
		}
	}

	/// <summary>Forgets the lines, as the user cleared the log. Those in files stay there.</summary>
	public void Clear()
	{
		lock (_lines)
			_lines.Clear();
	}

	/// <summary>
	/// Adds the lines that are in no file yet to their days’, while the user wants that: also those from before they did. In the
	/// background, as the folder may be slow or gone. The window calls this again and again, and tells the user what it returns.
	/// </summary>
	/// <param name="time">The time now, to tell when a folder that could not be written is tried again.</param>
	/// <returns>Why the log is not saved, once, and once that it is again; otherwise null.</returns>
	public (MessageBoxImage Image, string Message)? Save(DateTime time)
	{
		if (_writing is { IsCompleted: false })
			return null;
		if (!_settings.SaveLog)
		{
			// Switched on again, it tells anew what keeps it from saving.
			(_writing, _failedFolder) = (null, null);
			return null;
		}
		(MessageBoxImage, string)? news = null;
		if (_writing is not null)
		{
			var (folder, problem) = _writing.Result;
			_writing = null;
			if (problem is null)
			{
				if (_failedFolder is not null)
					news = (MessageBoxImage.Information, "The log is saved again.");
				_failedFolder = null;
			}
			else
			{
				if (_failedFolder != folder)
					news = (MessageBoxImage.Error, $"The log is not saved: {problem}");
				(_failedFolder, _retryAt) = (folder, time + RetryDelay);
			}
		}
		// Another folder chosen meanwhile is tried at once.
		if (HasNewLines && (_failedFolder != Folder || time >= _retryAt))
			_writing = Task.Run(Write);
		return news;
	}

	/// <summary>Saves what is left, as the program ends.</summary>
	public void Finish()
	{
		if (_settings.SaveLog)
			TryInTime(() => Write());
	}

	/// <summary>Lines are saved in order, so the last one tells.</summary>
	private bool HasNewLines
	{
		get
		{
			lock (_lines)
				return _lines.Count > 0 && !_lines[_lines.Count - 1].Saved;
		}
	}

	/// <returns>The folder, and why it could not be written, or null.</returns>
	private (string Folder, string? Problem) Write()
	{
		lock (_writeLock)
		{
			var folder = Folder;
			try
			{
				List<Line> lines;
				lock (_lines)
					lines = _lines.Where(l => !l.Saved).ToList();
				Directory.CreateDirectory(folder);
				foreach (var day in lines.GroupBy(l => l.Time.Date))
				{
					// A new file gets the mark that tells every program its text is UTF-8.
					File.AppendAllLines(GetDayFile(folder, day.Key), day.Select(l => l.Text), Encoding.UTF8);
					foreach (var line in day)
						line.Saved = true;
				}
				return (folder, null);
			}
			catch (Exception ex)
			{
				// Whatever it is, the user is told, and the lines wait for the next try: lost here, it would end the saving unseen.
				return (folder, ex.Message);
			}
		}
	}

	/// <summary>Does this in the background and waits for it, but not for long.</summary>
	/// <returns>True once it is done; false when it failed or took too long.</returns>
	private static bool TryInTime(Action action)
	{
		try
		{
			return Task.Run(action).Wait(MostWait);
		}
		catch (AggregateException)
		{
			return false;
		}
	}

	#endregion

	#region Crashes

	/// <summary>
	/// Saves the log and the error whenever an error ends the program, on whichever thread it comes. To be called before the tray
	/// icon is made: Windows Forms would show an error in what a click on it starts in a window of its own, and keep it to itself.
	/// </summary>
	public void WatchForCrashes()
	{
		System.Windows.Forms.Application.SetUnhandledExceptionMode(System.Windows.Forms.UnhandledExceptionMode.ThrowException);
		AppDomain.CurrentDomain.UnhandledException += Crashed;
	}

	/// <remarks>Without both attributes, .NET leaves out errors such as reading memory that is not the program’s.</remarks>
	[HandleProcessCorruptedStateExceptions, SecurityCritical]
	private void Crashed(object sender, UnhandledExceptionEventArgs e) => SaveCrash(e.ExceptionObject);

	/// <summary>Saves the log and the error that ends the program, while the user keeps a log.</summary>
	/// <param name="error">An <see cref="Exception"/>: its text has its kind, message, causes, and where in the program it was.</param>
	internal void SaveCrash(object error)
	{
		// Errors on two threads at once are one crash.
		if (!_settings.KeepLog || Interlocked.Exchange(ref _crashed, 1) == 1)
			return;
		var time = DateTime.Now;
		var name = $"{NameStart}{time.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture)}{CrashEnd}";
		var text = new List<string> { Heading, $"The log up to a crash at {Stamp(time)}, and the error at its end.", "" };
		lock (_lines)
			text.AddRange(_lines.Select(l => l.Text));
		text.Add($"{Stamp(time)}  {Describe(error)}");
		foreach (var folder in new[] { Folder, _defaultFolder }.Distinct())
		{
			if (TryInTime(() =>
			{
				Directory.CreateDirectory(folder);
				File.WriteAllLines(Path.Combine(folder, name), text, Encoding.UTF8);
			}))
				break;
		}
		Add(time, $"{Stamp(time)}  Error: Audio Mirror crashed: the log up to then and the error are in ‘{name}’.");
		Finish();
	}

	/// <summary>The error’s text, cleaned as the log’s is, line by line: its places in the program stay indented.</summary>
	private static string Describe(object error) => string.Join(Environment.NewLine, $"Crash: {error}".Split('\n')
		.Select(l => (l.StartsWith(" ", StringComparison.Ordinal) ? "  " : "") + LogPanel.Clean(l.TrimEnd())));

	/// <summary>The latest crash’s file that was not shown yet. Not for the window’s thread: the folder may be slow.</summary>
	/// <returns>Null when there is none, or its folder cannot be read now: a later start shows it then.</returns>
	public (string Name, string Text)? FindCrash()
	{
		try
		{
			var file = new[] { Folder, _defaultFolder }.Distinct().Where(Directory.Exists)
				.SelectMany(f => Directory.GetFiles(f, $"{NameStart}*{CrashEnd}"))
				.OrderBy(Path.GetFileName, StringComparer.Ordinal).LastOrDefault();
			// A name starts with the time, so a later one sorts after the one shown last.
			return file is null || string.CompareOrdinal(Path.GetFileName(file), _settings.CrashShown) <= 0
				? null
				: (Path.GetFileName(file), File.ReadAllText(file));
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	#endregion

	/// <summary>A line of the log.</summary>
	private sealed class Line
	{
		public Line(DateTime time, string text) => (Time, Text) = (time, text);

		public DateTime Time { get; }

		public string Text { get; }

		/// <summary>It is in its day’s file.</summary>
		public bool Saved { get; set; }
	}
}
