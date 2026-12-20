using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace JocysCom.AudioMirror.Tests;

/// <summary>The program as a whole. Nothing here starts it.</summary>
[TestClass]
public class AppTests
{
	/// <summary>
	/// The window’s title names the version and the build date, and the change log starts with that version: both are raised
	/// together.
	/// </summary>
	[TestMethod]
	public void TheTitleAndTheChangeLogNameTheSameVersion()
	{
		var title = Regex.Match(MainWindow.AppTitle, @"^Jocys\.com Audio Mirror (\d+\.\d+\.\d+\.0) • \d{4}-\d\d-\d\d$");
		Assert.IsTrue(title.Success, MainWindow.AppTitle);
		var changes = File.ReadAllText(Path.Combine(TestApp.Folder, "Documents", "ChangeLog.txt"));
		StringAssert.StartsWith(changes, $"## [{title.Groups[1].Value}] - ");
	}

	/// <summary>
	/// Windows’ DLLs are loaded from Windows’ own folder alone: one with the same name beside the program, as another download may
	/// be, is never run.
	/// </summary>
	[TestMethod]
	public void LoadsWindowsDllsFromWindowsFolderAlone()
	{
		var program = typeof(App).Assembly;
		Assert.AreEqual(DllImportSearchPath.System32, program.GetCustomAttribute<DefaultDllImportSearchPathsAttribute>()?.Paths);
		var all = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
		var calls = program.GetTypes().SelectMany(t => t.GetMethods(all)).Select(m => m.GetCustomAttribute<DllImportAttribute>())
			.Where(i => i is not null).ToList();
		Assert.IsTrue(calls.Count > 0);
		foreach (var call in calls)
			Assert.IsTrue(File.Exists(Path.Combine(Environment.SystemDirectory, call!.Value)), $"Windows has no {call.Value}.");
	}

	/// <summary>
	/// A screen reader, or voice control, ticks a check box without a click: only its Checked and Unchecked events, or a binding,
	/// tell of that.
	/// </summary>
	[TestMethod]
	public void NoCheckBoxWaitsForAClick()
	{
		XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
		var boxes = Directory.GetFiles(Path.Combine(TestApp.Folder, "AudioMirror"), "*.xaml")
			.SelectMany(file => XDocument.Load(file).Descendants()).Where(e => e.Name.LocalName == "CheckBox").ToList();
		Assert.IsTrue(boxes.Count > 5);
		Assert.AreEqual("", string.Join(", ", boxes.Where(b => b.Attribute("Click") is not null).Select(b => (string?)b.Attribute(x + "Name"))));
	}
}
