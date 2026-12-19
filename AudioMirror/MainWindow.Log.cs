using System.Windows;
using System.Windows.Automation;
using System.Windows.Shapes;

namespace JocysCom.AudioMirror;

/// <summary>
/// The window’s part for the Log tab: while the user keeps a log, it notes what the window says and its lists show. All on the
/// window’s thread: those that play the sound do nothing for it.
/// </summary>
public partial class MainWindow
{
	private const string LogHelp = "What happened, to help find out why something goes wrong. The dot is red after an error, until you have "
		+ "looked here or cleared the log.";

	private readonly LogFiles _logFiles;

	/// <summary>Where the last line went: to a file, to the Log tab alone while empty, or nowhere while null.</summary>
	private string? _logPlace;

	/// <summary>Shows whether a log is kept and saved, starts it, and shows the crash since the last start, if there was one.</summary>
	private void InitLog()
	{
		InfoPanel.HelpProvider.Add("Log", LogHelp, LogHeader);
		LogPanel.AddHelp(InfoPanel.HelpProvider);
		LogPanel.Show(_settings, _logFiles);
		LogPanel.SettingsChanged += (s, e) =>
		{
			StartLog();
			SaveSettings();
		};
		LogPanel.OpenRequested += (s, e) => OpenFolder(_logFiles.Folder);
		LogPanel.NewErrorChanged += (s, e) => ShowNewError();
		StartLog();
		ShowCrash();
	}

	/// <summary>Notes which Audio Mirror it is when the log starts, and when its lines go to another file, as on another day.</summary>
	private void StartLog()
	{
		var place = LogPanel.Keep ? _logFiles.CurrentFile ?? "" : null;
		if (place is not null && place != _logPlace && (place.Length > 0 || _logPlace is null))
			LogPanel.Start(LogFiles.Heading);
		_logPlace = place;
	}

	/// <summary>Shows the log and the error of a crash, the first time the program starts after it.</summary>
	private async void ShowCrash()
	{
		// In the background, as the folder may be on a network that is not there yet.
		if (!_settings.KeepLog || await Task.Run(_logFiles.FindCrash) is not { } crash)
			return;
		LogPanel.ShowCrash(crash.Text);
		_settings.CrashShown = crash.Name;
		SaveSettings();
		Tell(MessageBoxImage.Error, "Audio Mirror crashed last time: the ‘Log’ tab shows the log up to then and the error, saved as "
			+ $"‘{crash.Name}’.");
	}

	/// <summary>
	/// Colours the dot before the Log tab’s name, and shows there the error the user has not seen yet, as a device’s row shows its
	/// own.
	/// </summary>
	private void ShowNewError()
	{
		var error = LogPanel.NewError;
		LogDot.SetResourceReference(Shape.FillProperty, error is null ? "ColorInactive" : "ColorRecord");
		InfoPanel.HelpProvider.Controls[LogHeader] = error is null
			? new object[] { "Log", LogHelp, MessageBoxImage.Information }
			: new object[] { "Log", error, MessageBoxImage.Error };
		AutomationProperties.SetHelpText(LogTab, error ?? "");
	}

	/// <summary>Tells the user something: above the tabs, for as long as it takes to read, and in the log.</summary>
	private void Tell(MessageBoxImage image, string message)
	{
		InfoPanel.SetWithTimeout(image, message);
		LogPanel.Add(message, image);
	}

	/// <summary>Tells the user several things at once, with the icon of the worst: an error’s value is the least, then a warning’s.</summary>
	private void Tell(IReadOnlyCollection<(MessageBoxImage Image, string Message)> results)
		=> Tell(results.Min(r => r.Image), string.Join(" ", results.Select(r => r.Message)));

	/// <summary>
	/// Notes what changed since the last time: the devices and listeners, listening itself, and the players’ delay. Then saves what
	/// is new, while the user wants files.
	/// </summary>
	private void LogChanges()
	{
		// An audio delay being typed is noted once it is used.
		if (TypedDelay is not null)
			return;
		StartLog();
		var time = SteadyClock.UtcNow;
		var (listening, image) = !_settings.Listeners.Enabled ? ("off", MessageBoxImage.None)
			: _listenerHub is { IsRunning: true } ? ("on", MessageBoxImage.None)
			: ($"on, but not possible now. {_listenerHub?.Problem ?? "The ‘Devices’ tab says why."}", MessageBoxImage.Warning);
		LogPanel.AddChanges(_items.Select(i => (i.DeviceId, i.Name, LogPanel.Describe(i), i.ProblemImage))
			.Append(("listening", "Listening in browsers", listening, image))
			.Append(("players", "Audio delay for video players", _settings.PlayerDelay is not { } delay ? "none"
				: $"{delay} ms{(_settings.PlayerDelayFixed ? ", fixed" : "")}", MessageBoxImage.None)), time);
		if (_logFiles.Save(time) is { } news)
			Tell(news.Image, news.Message);
	}
}
