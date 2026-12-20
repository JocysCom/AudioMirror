using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Markup;
using System.Xml.Linq;

namespace JocysCom.AudioMirror.Tests;

/// <summary>Audio Mirror’s resources for an application of the tests’ own: making the program’s would start it.</summary>
internal static class AppResources
{
	/// <summary>The resources in App.xaml’s markup, in the light theme and Windows’ own font, as the program puts them there at its start.</summary>
	public static ResourceDictionary Load([CallerFilePath] string testFile = "")
	{
		var markup = XDocument.Load(Path.Combine(Path.GetDirectoryName(testFile)!, "..", "AudioMirror", "App.xaml"))
			.Descendants().First(e => e.Name.LocalName == "ResourceDictionary").ToString();
		// As a stream: given text and a context, WPF reads the text in Windows’ old encoding, which has no ’.
		var resources = (ResourceDictionary)XamlReader.Load(new MemoryStream(Encoding.UTF8.GetBytes(markup)),
			new ParserContext { BaseUri = new Uri("pack://application:,,,/JocysCom-AudioMirror;component/App.xaml") });
		AppFonts.Show(new AppSettings(), resources);
		return resources;
	}
}
