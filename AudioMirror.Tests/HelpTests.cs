using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace JocysCom.AudioMirror.Tests;

/// <summary>The Help tab, without a window. The clipboard is never touched.</summary>
[TestClass]
public class HelpTests
{
	/// <summary>
	/// Select All takes the whole Help tab, and a copy holds its text alone, without the theme’s colours, without the spaces that only
	/// make room on the shapes, and without the blank line that stands for the picture.
	/// </summary>
	[TestMethod]
	public void LetsTheHelpTabBeSelectedAndCopiedAsPlainText() => TestApp.RunOnItsOwnThread(() =>
	{
		var viewer = (FlowDocumentScrollViewer)new HelpPanel().Content;
		viewer.ApplyTemplate();
		ApplicationCommands.SelectAll.Execute(null, viewer);
		var all = new TextRange(viewer.Document.ContentStart, viewer.Document.ContentEnd).Text;
		Assert.AreEqual(all, viewer.Selection.Text);
		Assert.IsTrue(ApplicationCommands.Copy.CanExecute(null, viewer), "The selected text cannot be copied.");
		var text = all.Replace("\u202F", "").Replace("\u2007", "").TrimStart();
		StringAssert.StartsWith(text, "Intro\r\n");
		// After a check box and in a drop-down, the names start and end as they are read.
		StringAssert.Contains(text, "\r\n‘Auto configure’ does this without a click on CONFIGURE, whenever");
		StringAssert.Contains(text, "\r\nbased\u00A0on\u00A0a\u00A0fixed\u00A0delay – you can set");
		foreach (var format in new[]
		{
			DataFormats.UnicodeText, DataFormats.Text, DataFormats.Rtf, DataFormats.Xaml, DataFormats.XamlPackage,
		})
		{
			var copy = new DataObject();
			var offered = new DataObjectSettingDataEventArgs(copy, format);
			viewer.RaiseEvent(offered);
			// WPF adds nothing of its own: the page has set its text, and no other format.
			Assert.IsTrue(offered.CommandCancelled, format);
			var isText = format == DataFormats.UnicodeText || format == DataFormats.Text;
			Assert.AreEqual(isText ? text : null, copy.GetData(format), format);
		}
	});

	/// <summary>
	/// The web page’s help is the same text in the page’s own markup: whoever changes one changes the other. Only the program has the
	/// credits, and only the page names an adapter, as it shows a picture of it.
	/// </summary>
	[TestMethod]
	public void SaysTheSameAsTheWebPage() => TestApp.RunOnItsOwnThread(() =>
	{
		var page = File.ReadAllText(Path.Combine(TestApp.Folder, "_Resources", "JocysCom_AudioMirror_Help.txt"));
		// The page breaks its lines by its markup alone.
		page = Regex.Replace(page.Substring(page.IndexOf("<h1>Intro</h1>")), @"\s+", " ");
		page = Regex.Replace(page, @"<(p|h\d|li|br)\b[^>]*>", "\n");
		page = WebUtility.HtmlDecode(Regex.Replace(page, "<[^>]*>", ""));
		var document = ((FlowDocumentScrollViewer)new HelpPanel().Content).Document;
		var tab = new TextRange(document.ContentStart, document.ContentEnd).Text;
		tab = Regex.Replace(tab.Substring(0, tab.IndexOf("\r\nCredits\r\n")).Replace("\u202F", "").Replace("\u2007", ""), @"(\d+\.|•)\t", "");
		var (said, wanted) = (Lines(tab), Lines(page).Select(l => l.Replace("such as Sabrent AU-MMSA", "such as a USB one")).ToList());
		for (var i = 0; i < Math.Max(said.Count, wanted.Count); i++)
			Assert.AreEqual(wanted.ElementAtOrDefault(i), said.ElementAtOrDefault(i), "The web page’s text comes first, the Help tab’s second.");

		static List<string> Lines(string text) => text.Split('\n').Select(l => Regex.Replace(l, @"\s+", " ").Trim()).Where(l => l.Length > 0).ToList();
	});

	/// <summary>
	/// The names of buttons, tabs and drop-downs are on shapes, in the numbered steps too. A name’s shape is one, so no name may
	/// break over two lines.
	/// </summary>
	[TestMethod]
	public void KeepsEachNameOnAShapeInOnePiece() => TestApp.RunOnItsOwnThread(() =>
	{
		var document = ((FlowDocumentScrollViewer)new HelpPanel().Content).Document;
		var names = TextShapes.Marked(document.Blocks).OfType<Run>().Select(r => r.Text).ToList();
		foreach (var name in new[] { "Install\u00A0Certificate", "Allow\u00A0this\u00A0network", "Listen", "Options" })
			CollectionAssert.Contains(names, $"\u202F\u202F{name}\u202F\u202F");
		foreach (var name in names)
			Assert.IsFalse(name.Contains(' '), $"“{name}” may break.");
	});

	/// <summary>The steps and points are lists: a copy keeps their numbers and bullets, in front of each one.</summary>
	[TestMethod]
	public void KeepsTheNumbersAndBulletsInACopy() => TestApp.RunOnItsOwnThread(() =>
	{
		var document = ((FlowDocumentScrollViewer)new HelpPanel().Content).Document;
		var lines = Lines(document.ContentStart, document.ContentEnd);
		var lists = Lists(document.Blocks).ToList();
		foreach (var style in new[] { TextMarkerStyle.Decimal, TextMarkerStyle.Disc })
			Assert.IsTrue(lists.Any(l => l.MarkerStyle == style), $"No list with {style}.");
		foreach (var list in lists)
			foreach (var (item, index) in list.ListItems.Select((item, index) => (item, index)))
			{
				// WPF itself puts the number or bullet in the text of a range that starts at an item.
				var line = Lines(item.ContentStart, item.ContentEnd)[0];
				StringAssert.StartsWith(line, list.MarkerStyle == TextMarkerStyle.Decimal ? $"{index + 1}.\t" : "\u2022\t");
				CollectionAssert.Contains(lines, line);
			}

		static string[] Lines(TextPointer start, TextPointer end) => new TextRange(start, end).Text.Split(new[] { "\r\n" }, StringSplitOptions.None);

		// A point may have points of its own.
		static IEnumerable<List> Lists(IEnumerable<Block> blocks)
			=> blocks.OfType<List>().SelectMany(list => list.ListItems.SelectMany(item => Lists(item.Blocks)).Prepend(list));
	});
}
