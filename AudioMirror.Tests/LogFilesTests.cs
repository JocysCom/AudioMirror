using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;

namespace JocysCom.AudioMirror.Tests;

/// <summary>The log’s files, in a folder of their own under the temporary folder, never the user’s.</summary>
[TestClass]
public class LogFilesTests
{
	private static readonly DateTime Monday = new(2026, 12, 14, 23, 59, 58);
	private static readonly DateTime Tuesday = new(2026, 12, 15, 0, 0, 1);

	private string _folder = "";

	[TestInitialize]
	public void Initialize() => _folder = Path.Combine(Path.GetTempPath(), "AudioMirrorTests_" + Guid.NewGuid().ToString("N"));

	[TestCleanup]
	public void Cleanup()
	{
		if (Directory.Exists(_folder))
			Directory.Delete(_folder, true);
	}

	[TestMethod]
	public void SavesTheLinesOfEachDayInAFileOfItsOwn()
	{
		var files = new LogFiles(new AppSettings { KeepLog = true, SaveLog = true }, _folder);
		files.Add(Monday, "2026-12-14 23:59:58  “Kopfhörer”: Source (∅)");
		files.Add(Tuesday, "2026-12-15 00:00:01  one");
		Save(files);
		files.Add(Tuesday, "2026-12-15 00:00:01  two");
		Save(files);
		CollectionAssert.AreEqual(new[] { "AudioMirror_2026-12-14.txt", "AudioMirror_2026-12-15.txt" }, Names());
		Assert.AreEqual("2026-12-14 23:59:58  “Kopfhörer”: Source (∅)\r\n", Read("AudioMirror_2026-12-14.txt"));
		Assert.AreEqual("2026-12-15 00:00:01  one\r\n2026-12-15 00:00:01  two\r\n", Read("AudioMirror_2026-12-15.txt"), "Each line once, in order.");
		// The mark at the start, and no other further on, tells every program that the text is UTF-8.
		var bytes = File.ReadAllBytes(Path.Combine(_folder, "AudioMirror_2026-12-15.txt"));
		CollectionAssert.AreEqual(Encoding.UTF8.GetPreamble(), bytes.Take(3).ToArray());
		Assert.AreEqual(1, bytes.Count(b => b == 0xEF), "A file that is added to gets no second mark.");
	}

	/// <summary>An error has just been noted: the user wants files from now on, and that error in them.</summary>
	[TestMethod]
	public void SavesWhatWasNotedBeforeToo()
	{
		var settings = new AppSettings { KeepLog = true };
		var files = new LogFiles(settings, _folder);
		files.Add(Monday, "before");
		Assert.IsNull(files.CurrentFile);
		Save(files);
		Assert.IsFalse(Directory.Exists(_folder), "Nothing is saved until the user asks for it.");
		settings.SaveLog = true;
		Assert.AreEqual(Path.Combine(_folder, $"AudioMirror_{DateTime.Today:yyyy-MM-dd}.txt"), files.CurrentFile);
		Save(files);
		settings.SaveLog = false;
		files.Add(Monday, "while off");
		Save(files);
		Assert.AreEqual("before\r\n", Read("AudioMirror_2026-12-14.txt"));
		settings.SaveLog = true;
		Save(files);
		Assert.AreEqual("before\r\nwhile off\r\n", Read("AudioMirror_2026-12-14.txt"));
	}

	/// <summary>The folder is on a drive that is away, or may not be written: the user is told once, and no line is lost.</summary>
	[TestMethod]
	public void TriesAgainWhenTheFolderCannotBeWritten()
	{
		var settings = new AppSettings { KeepLog = true, SaveLog = true, LogFolder = Block("there") };
		var files = new LogFiles(settings, Path.Combine(_folder, "default"));
		var time = DateTime.UtcNow;
		files.Add(Monday, "one");
		Assert.IsNull(files.Save(time), "Nothing to tell yet.");
		var told = WaitForNews(files, time);
		Assert.AreEqual(MessageBoxImage.Error, told.Image);
		StringAssert.StartsWith(told.Message, "The log is not saved: ");
		files.Add(Monday, "two");
		Save(files, time.AddSeconds(9));
		// The drive is back.
		File.Delete(Path.GetDirectoryName(settings.LogFolder)!);
		Save(files, time.AddSeconds(9));
		Assert.IsFalse(Directory.Exists(settings.LogFolder), "It is left alone for ten seconds.");
		Assert.AreEqual((MessageBoxImage.Information, "The log is saved again."), WaitForNews(files, time.AddSeconds(10)));
		Assert.AreEqual("one\r\ntwo\r\n", File.ReadAllText(Path.Combine(settings.LogFolder, "AudioMirror_2026-12-14.txt")));
		Assert.IsFalse(Directory.Exists(Path.Combine(_folder, "default")), "Not elsewhere behind the user’s back.");
		// It is gone again and stays away, however often it is tried.
		Directory.Delete(Path.GetDirectoryName(settings.LogFolder)!, true);
		Block("there");
		files.Add(Monday, "three");
		Assert.AreEqual(MessageBoxImage.Error, WaitForNews(files, time.AddMinutes(1)).Image);
		for (var minutes = 2; minutes < 5; minutes++)
			Save(files, time.AddMinutes(minutes));
	}

	/// <summary>The user chooses another folder, or ticks the box again: that is tried at once, and told anew.</summary>
	[TestMethod]
	public void TriesAnotherFolderAtOnce()
	{
		var settings = new AppSettings { KeepLog = true, SaveLog = true, LogFolder = Block("there") };
		var files = new LogFiles(settings, _folder);
		var time = DateTime.UtcNow;
		files.Add(Monday, "one");
		WaitForNews(files, time);
		settings.LogFolder = Block("there too");
		Assert.AreEqual(MessageBoxImage.Error, WaitForNews(files, time).Image, "The user learns at once that this one does not do either.");
		settings.SaveLog = false;
		Assert.IsNull(files.Save(time));
		settings.SaveLog = true;
		Assert.AreEqual(MessageBoxImage.Error, WaitForNews(files, time).Image, "Nor when they tick the box again.");
		settings.LogFolder = Path.Combine(_folder, "good");
		Assert.AreEqual(MessageBoxImage.Information, WaitForNews(files, time).Image);
		Assert.AreEqual("one\r\n", Read(@"good\AudioMirror_2026-12-14.txt"));
	}

	[TestMethod]
	public void SavesWhatIsLeftAsTheProgramEnds()
	{
		var settings = new AppSettings { KeepLog = true };
		var files = new LogFiles(settings, _folder);
		files.Add(Monday, "last");
		files.Finish();
		Assert.IsFalse(Directory.Exists(_folder), "Not while the user wants no files.");
		settings.SaveLog = true;
		files.Finish();
		Assert.AreEqual("last\r\n", Read("AudioMirror_2026-12-14.txt"));
	}

	/// <summary>The log up to the crash, then the error with its causes and places, in one file to read or send.</summary>
	[TestMethod]
	public void ACrashGetsAFileOfItsOwn()
	{
		var files = new LogFiles(new AppSettings { KeepLog = true }, _folder);
		files.Add(Monday, "2026-12-14 23:59:58  before");
		files.SaveCrash(MakeError());
		var name = Names().Single();
		StringAssert.Matches(name, new(@"^AudioMirror_\d{4}-\d\d-\d\d_\d\d-\d\d-\d\d_Crash\.txt$"));
		var lines = Read(name).Split(new[] { "\r\n" }, StringSplitOptions.None);
		Assert.AreEqual(LogFiles.Heading, lines[0]);
		StringAssert.Matches(lines[0], new(@"^Jocys\.com Audio Mirror \d+\.\d+\.\d+\.0 • \d{4}-\d\d-\d\d, Microsoft Windows 10\.0\.\d+"),
			"Which copy of the program it was, and on which Windows.");
		StringAssert.Matches(lines[1], new(@"^The log up to a crash at \d{4}-\d\d-\d\d \d\d:\d\d:\d\d, and the error at its end\.$"));
		Assert.AreEqual("|2026-12-14 23:59:58  before", $"{lines[2]}|{lines[3]}");
		StringAssert.Matches(lines[4], new(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d  Crash: System\.InvalidOperationException: No way to \(link\) or \(address\)\. ---> "
			+ @"System\.IO\.IOException: '%USERPROFILE%\\x' is in use\.$"), "What could help someone get in, or names the account, is left out here too.");
		StringAssert.StartsWith(lines[5], $"   at JocysCom.AudioMirror.Tests.LogFilesTests.{nameof(MakeError)}(");
		Assert.IsTrue(lines.Any(l => l == "   --- End of inner exception stack trace ---"), string.Join("\n", lines));
		Assert.AreEqual("", lines[lines.Length - 1]);
	}

	/// <summary>An error as a real one is: thrown, with a cause, and with what must not be told.</summary>
	[MethodImpl(MethodImplOptions.NoInlining)]
	private static Exception MakeError()
	{
		try
		{
			try
			{
				throw new IOException($@"'{Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)}\x' is in use.");
			}
			catch (IOException ex)
			{
				throw new InvalidOperationException("No way to http://192.168.1.10:8765/#c=abc or 192.168.1.35.", ex);
			}
		}
		catch (InvalidOperationException ex)
		{
			return ex;
		}
	}

	/// <summary>With the log saved day by day too, the day’s file says which file has the crash.</summary>
	[TestMethod]
	public void TheDaysFileNamesTheCrash()
	{
		var files = new LogFiles(new AppSettings { KeepLog = true, SaveLog = true }, _folder);
		files.Add(DateTime.Now, "before");
		files.SaveCrash(new InvalidOperationException("It broke."));
		// Another thread fails while the program ends.
		files.SaveCrash(new InvalidOperationException("That too."));
		var crash = Names().Single(n => n.EndsWith("_Crash.txt"));
		StringAssert.Contains(Read(crash), "  Crash: System.InvalidOperationException: It broke.");
		Assert.AreEqual(2, Names().Length);
		var day = Read(Names().Single(n => n != crash));
		StringAssert.Matches(day, new($@"^before\r\n\d{{4}}-\d\d-\d\d \d\d:\d\d:\d\d  Error: Audio Mirror crashed: .* ‘{crash.Replace(".", @"\.")}’\.\r\n$"));
	}

	[TestMethod]
	public void SavesNoCrashWhileNoLogIsKept()
	{
		new LogFiles(new AppSettings { SaveLog = true }, _folder).SaveCrash(new InvalidOperationException());
		Assert.IsFalse(Directory.Exists(_folder));
	}

	/// <summary>The folder the user chose is gone, as on a USB stick: the crash is saved in the default one, and found there.</summary>
	[TestMethod]
	public void SavesACrashInTheDefaultFolderWhenTheOtherIsGone()
	{
		var settings = new AppSettings { KeepLog = true, LogFolder = Block("there") };
		var files = new LogFiles(settings, Path.Combine(_folder, "default"));
		files.SaveCrash(new InvalidOperationException("It broke."));
		StringAssert.Contains(files.FindCrash()!.Value.Text, "It broke.");
		Assert.AreEqual(1, Directory.GetFiles(Path.Combine(_folder, "default")).Length);
		// Otherwise only there.
		settings.LogFolder = Path.Combine(_folder, "good");
		new LogFiles(settings, Path.Combine(_folder, "other")).SaveCrash(new InvalidOperationException("It broke."));
		Assert.AreEqual(1, Directory.GetFiles(settings.LogFolder).Length);
		Assert.IsFalse(Directory.Exists(Path.Combine(_folder, "other")));
	}

	[TestMethod]
	public void FindsTheLatestCrashUntilItIsShown()
	{
		var settings = new AppSettings { KeepLog = true };
		var files = new LogFiles(settings, _folder);
		Assert.IsNull(files.FindCrash(), "There is no folder yet.");
		Directory.CreateDirectory(_folder);
		File.WriteAllText(Path.Combine(_folder, "AudioMirror_2026-12-17.txt"), "a day");
		Assert.IsNull(files.FindCrash(), "A day’s file is none.");
		File.WriteAllText(Path.Combine(_folder, "AudioMirror_2026-12-17_09-00-00_Crash.txt"), "later “∅”");
		File.WriteAllText(Path.Combine(_folder, "AudioMirror_2026-12-16_22-00-00_Crash.txt"), "earlier");
		Assert.AreEqual(("AudioMirror_2026-12-17_09-00-00_Crash.txt", "later “∅”"), files.FindCrash());
		settings.CrashShown = "AudioMirror_2026-12-17_09-00-00_Crash.txt";
		Assert.IsNull(files.FindCrash(), "Each is shown once.");
		File.WriteAllText(Path.Combine(_folder, "AudioMirror_2026-12-17_15-42-10_Crash.txt"), "another");
		Assert.AreEqual("another", files.FindCrash()!.Value.Text);
	}

	/// <summary>However long the program runs, the lines take little memory, and the latest are there for a crash.</summary>
	[TestMethod]
	public void KeepsTheLatestLines()
	{
		var files = new LogFiles(new AppSettings { KeepLog = true }, _folder);
		for (var i = 0; i < 2 * LogFiles.MostLines; i++)
			files.Add(Monday, $"line {i}");
		files.SaveCrash(new InvalidOperationException());
		var lines = Read(Names().Single()).Split('\n').Select(l => l.TrimEnd()).Where(l => l.StartsWith("line ")).ToList();
		Assert.IsTrue(lines.Count <= LogFiles.MostLines && lines.Count >= LogFiles.MostLines / 2, $"{lines.Count} lines are kept.");
		CollectionAssert.AreEqual(Enumerable.Range(2 * LogFiles.MostLines - lines.Count, lines.Count).Select(i => $"line {i}").ToList(), lines);
	}

	[TestMethod]
	public void ForgetsWhatTheUserCleared()
	{
		var files = new LogFiles(new AppSettings { KeepLog = true }, _folder);
		files.Add(Monday, "private");
		files.Clear();
		files.Add(Monday, "after");
		files.SaveCrash(new InvalidOperationException());
		var text = Read(Names().Single());
		Assert.IsFalse(text.Contains("private"));
		StringAssert.Contains(text, "after");
	}

	[TestMethod]
	public void UsesTheFolderTheUserChose()
	{
		var settings = new AppSettings();
		Assert.AreEqual(Path.Combine(AppSettings.DefaultFolder, "Logs"), new LogFiles(settings).Folder, "Beside the settings until then.");
		settings.LogFolder = @"D:\Logs";
		Assert.AreEqual(@"D:\Logs", new LogFiles(settings).Folder);
	}

	/// <summary>A folder that cannot be made, as a file stands where its parent would.</summary>
	private string Block(string name)
	{
		Directory.CreateDirectory(_folder);
		File.WriteAllText(Path.Combine(_folder, name), "");
		return Path.Combine(_folder, name, "Logs");
	}

	private string[] Names() => Directory.GetFiles(_folder).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();

	private string Read(string name) => File.ReadAllText(Path.Combine(_folder, name));

	/// <summary>Has the new lines saved, as the window does again and again, and waits until they are: nothing is told.</summary>
	private static void Save(LogFiles files, DateTime? time = null)
	{
		for (var i = 0; i < 10; i++)
		{
			Assert.IsNull(files.Save(time ?? DateTime.UtcNow));
			Thread.Sleep(10);
		}
	}

	private static (MessageBoxImage Image, string Message) WaitForNews(LogFiles files, DateTime time)
	{
		for (var end = DateTime.UtcNow.AddSeconds(10); DateTime.UtcNow < end; Thread.Sleep(5))
			if (files.Save(time) is { } news)
				return news;
		throw new AssertFailedException("The user was told nothing.");
	}
}
