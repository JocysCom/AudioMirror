using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace JocysCom.AudioMirror.WindowTests;

/// <summary>
/// Browse, with Windows’ own dialog on the hidden desktop, answered from another thread. Windows notes the folders a dialog
/// shows in the user’s registry: they are put back after it.
/// </summary>
internal static class FolderCheck
{
	private const string Notes = @"Software\Microsoft\Windows\CurrentVersion\Explorer\ComDlg32";
	private const string Title = "Folder for the log’s files";

	private delegate bool EnumProc(IntPtr window, IntPtr parameter);
	[DllImport("user32.dll")]
	private static extern bool EnumDesktopWindows(IntPtr desktop, EnumProc found, IntPtr parameter);
	[DllImport("user32.dll")]
	private static extern bool EnumChildWindows(IntPtr parent, EnumProc found, IntPtr parameter);
	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetClassName(IntPtr window, StringBuilder name, int size);
	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr wParam, StringBuilder text, int flags, int timeout, out IntPtr result);
	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr wParam, string text, int flags, int timeout, out IntPtr result);
	[DllImport("user32.dll")]
	private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
	[DllImport("user32.dll")]
	private static extern bool IsWindowVisible(IntPtr window);
	[DllImport("user32.dll")]
	private static extern bool IsWindowEnabled(IntPtr window);
	[DllImport("user32.dll")]
	private static extern int GetDlgCtrlID(IntPtr window);
	[DllImport("user32.dll")]
	private static extern IntPtr GetWindow(IntPtr window, int which);

	public static void Run(string folder, IntPtr desktop)
	{
		var recent = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
		var links = new HashSet<string>(Directory.GetFiles(recent));
		var before = Read();
		try
		{
			Check(folder, desktop);
		}
		finally
		{
			// Windows may note it a moment later.
			Stage.Wait(2);
			PutBack(before);
			var after = Read();
			Stage.Report(before.Count == after.Count && before.All(b => after.TryGetValue(b.Key, out var a) && a.Kind == b.Value.Kind && Same(a.Value, b.Value.Value)),
				$"Windows’ notes are as before: {before.Count} values");
			foreach (var link in Directory.GetFiles(recent).Where(l => !links.Contains(l)))
				Stage.Note($"       new among the recent files: {Path.GetFileName(link)}");
		}
	}

	private static void Check(string folder, IntPtr desktop)
	{
		using var stage = new Stage(folder, prepare: s => s.KeepLog = true);
		stage.Open("source", "buds", "monitor");
		stage.Tab("Log");
		var panel = stage.Window.LogPanel;
		var main = new System.Windows.Interop.WindowInteropHelper(stage.Window).Handle;

		// The log’s folder is not there yet: the nearest one above it is shown.
		var seen = Answer(desktop, main, null);
		stage.Use(panel.BrowseButton);
		Stage.Note(seen.Result.Children);
		Stage.Report(seen.Result.Modern, "Windows’ own new dialog");
		Stage.Report(seen.Result.Owner && seen.Result.Disabled, "it belongs to the window, which waits");
		Stage.Report(seen.Result.Address.EndsWith(Path.GetFileName(folder)), $"it starts at the nearest folder: {seen.Result.Address}");
		Stage.Report(stage.Settings.LogFolder is null && panel.FolderBox.Text == stage.Logs, "cancelled: nothing changed");
		Stage.Report(IsWindowEnabled(main), "the window goes on");

		var chosen = Path.Combine(folder, "Žurnalas “∅” a.b");
		Directory.CreateDirectory(chosen);
		seen = Answer(desktop, main, chosen);
		stage.Use(panel.BrowseButton);
		_ = seen.Result;
		stage.Is(chosen, stage.Settings.LogFolder ?? "", "chosen");
		stage.Is(chosen, panel.FolderBox.Text, "shown");
		stage.Is(chosen, AppSettings.Load(AppSettings.DefaultPath).LogFolder ?? "", "saved");
		stage.ClickWhole(panel.SaveCheckBox);
		stage.Keep(1);
		Stage.Report(Directory.GetFiles(chosen).Length == 1, "the log goes there");

		seen = Answer(desktop, main, null);
		stage.Use(panel.BrowseButton);
		Stage.Report(seen.Result.Address.EndsWith(Path.GetFileName(chosen)), $"and the dialog starts there: {seen.Result.Address}");
		stage.Settings.SaveLog = false;
		Directory.Delete(chosen, true);
	}

	/// <summary>Waits for the dialog, reads it, then types a folder and presses its button, or Cancel.</summary>
	private static Task<(string Children, bool Modern, bool Owner, bool Disabled, string Address)> Answer(IntPtr desktop, IntPtr main, string? path) => Task.Run(() =>
	{
		var dialog = IntPtr.Zero;
		for (var end = DateTime.UtcNow.AddSeconds(30); dialog == IntPtr.Zero; Thread.Sleep(50))
		{
			if (DateTime.UtcNow > end)
				throw new TimeoutException("No dialog.");
			EnumDesktopWindows(desktop, (w, _) =>
			{
				if (Class(w) == "#32770" && IsWindowVisible(w) && Text(w) == Title)
					dialog = w;
				return true;
			}, IntPtr.Zero);
		}
		Thread.Sleep(1500);
		try
		{
			return Read(dialog, main, path);
		}
		catch
		{
			// Otherwise the window would wait for ever.
			PostMessage(dialog, 0x111, (IntPtr)2, IntPtr.Zero);
			throw;
		}
	});

	private static (string Children, bool Modern, bool Owner, bool Disabled, string Address) Read(IntPtr dialog, IntPtr main, string? path)
	{
		var children = new List<(IntPtr Window, string Class, int Id, string Text)>();
		EnumChildWindows(dialog, (w, _) => { children.Add((w, Class(w), GetDlgCtrlID(w), Text(w))); return true; }, IntPtr.Zero);
		var seen = (string.Join("\n", children.Select(c => $"       {c.Class} {c.Id} {c.Text}")), children.Any(c => c.Class == "SHELLDLL_DefView"),
			GetWindow(dialog, 4) == main, !IsWindowEnabled(main),
			children.Where(c => c.Class == "ToolbarWindow32" && c.Text.Contains("\\")).Select(c => c.Text).FirstOrDefault()
				?? children.Where(c => c.Class == "ToolbarWindow32" && c.Text.Contains(": ")).Select(c => c.Text).FirstOrDefault() ?? "");
		if (path is null)
			PostMessage(dialog, 0x111, (IntPtr)2, IntPtr.Zero);
		else
		{
			var edit = children.Single(c => c.Class == "Edit" && c.Id == 1152).Window;
			SendMessageTimeout(edit, 0xC, IntPtr.Zero, path, 2, 2000, out _);
			Thread.Sleep(300);
			PostMessage(children.Single(c => c.Class == "Button" && c.Id == 1).Window, 0xF5, IntPtr.Zero, IntPtr.Zero);
		}
		return seen;
	}

	private static string Class(IntPtr window)
	{
		var name = new StringBuilder(256);
		GetClassName(window, name, name.Capacity);
		return name.ToString();
	}

	private static string Text(IntPtr window)
	{
		var text = new StringBuilder(1024);
		SendMessageTimeout(window, 0xD, (IntPtr)text.Capacity, text, 2, 500, out _);
		return text.ToString();
	}

	#region The user’s notes

	private static Dictionary<(string Key, string Name), (RegistryValueKind Kind, object Value)> Read()
	{
		var values = new Dictionary<(string, string), (RegistryValueKind, object)>();
		Add(Notes);
		return values;

		void Add(string path)
		{
			using var key = Registry.CurrentUser.OpenSubKey(path);
			if (key is null)
				return;
			// The key itself, also without values.
			values[(path, "\0")] = (RegistryValueKind.None, "");
			foreach (var name in key.GetValueNames())
				values[(path, name)] = (key.GetValueKind(name), key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)!);
			foreach (var name in key.GetSubKeyNames())
				Add($@"{path}\{name}");
		}
	}

	private static bool Same(object a, object b) => a is byte[] x && b is byte[] y ? x.SequenceEqual(y) : Equals(a, b);

	private static void PutBack(Dictionary<(string Key, string Name), (RegistryValueKind Kind, object Value)> before)
	{
		foreach (var ((path, name), (kind, value)) in Read().Select(p => (p.Key, p.Value)))
		{
			if (name == "\0" || before.TryGetValue((path, name), out var old) && old.Kind == kind && Same(old.Value, value))
				continue;
			using var key = Registry.CurrentUser.OpenSubKey(path, true)!;
			if (before.TryGetValue((path, name), out old))
			{
				key.SetValue(name, old.Value, old.Kind);
				Stage.Note($"       put back: {path.Substring(Notes.Length)} {name}");
			}
			else
			{
				key.DeleteValue(name);
				Stage.Note($"       taken out: {path.Substring(Notes.Length)} {name}");
			}
		}
		foreach (var ((path, name), (kind, value)) in before.Select(p => (p.Key, p.Value)))
		{
			using var key = Registry.CurrentUser.OpenSubKey(path, true);
			if (name != "\0" && key is not null && !key.GetValueNames().Contains(name))
			{
				key.SetValue(name, value, kind);
				Stage.Note($"       given back: {path.Substring(Notes.Length)} {name}");
			}
		}
	}

	#endregion
}
