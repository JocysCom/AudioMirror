using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Markup;

namespace JocysCom.AudioMirror;

/// <summary>
/// A size in markup that follows the text: this many times the font size of the element, or of the one named in <see cref="Of"/>,
/// rounded.
/// </summary>
[MarkupExtensionReturnType(typeof(double))]
public sealed class Em : MarkupExtension, IValueConverter
{
	private readonly double _times;

	public Em(double times) => _times = times;

	/// <summary>The name of the element whose font counts; its own while null.</summary>
	public string? Of { get; set; }

	public override object ProvideValue(IServiceProvider serviceProvider)
	{
		var binding = new Binding { Path = new PropertyPath(TextElement.FontSizeProperty), Converter = this };
		if (Of is null)
			binding.RelativeSource = RelativeSource.Self;
		else
			binding.ElementName = Of;
		return binding.ProvideValue(serviceProvider);
	}

	public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => Math.Round((double)value * _times);

	public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
