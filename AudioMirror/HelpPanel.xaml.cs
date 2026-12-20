using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace JocysCom.AudioMirror;

/// <summary>The Help tab: step-by-step guides for whole tasks, to read, select and copy.</summary>
public partial class HelpPanel : UserControl
{
	public HelpPanel()
	{
		InitializeComponent();
		Diagram.IsVisibleChanged += Diagram_IsVisibleChanged;
		// A third of the tab is left for text, so it is clear that there is help under the picture.
		HelpBox.SizeChanged += (s, e) => Diagram.MaxHeight = Math.Floor(HelpBox.ActualHeight * 2 / 3);
		// Text has no padding, so narrow spaces make room round each name on a shape. No-break ones within it keep it on one line,
		// as its shape is one.
		foreach (var name in TextShapes.Marked(HelpBox.Document.Blocks).OfType<Run>().ToList())
			name.Text = $"\u202F\u202F{name.Text.Replace(' ', '\u00A0')}\u202F\u202F";
	}

	/// <summary>Reads the picture once the tab is first shown, so that the program starts without waiting for it.</summary>
	private void Diagram_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
	{
		Diagram.IsVisibleChanged -= Diagram_IsVisibleChanged;
		using var file = Application.GetResourceStream(new Uri("/JocysCom-AudioMirror;component/Diagram.svg", UriKind.Relative)).Stream;
		Diagram.Source = new DrawingImage(SvgPicture.Read(file));
	}

	/// <summary>
	/// Copies the text alone: with its colours, the dark theme’s pale text would stay pale where it is pasted. The narrow and the
	/// figure spaces, which only make room on the shapes, are left out, and so is the blank line that stands for the picture.
	/// </summary>
	private void HelpBox_SettingData(object sender, DataObjectSettingDataEventArgs e)
	{
		if (e.Format == DataFormats.UnicodeText || e.Format == DataFormats.Text)
			e.DataObject.SetData(e.Format, HelpBox.Selection.Text.Replace("\u202F", "").Replace("\u2007", "").TrimStart());
		// The text is set above; every other format is left out.
		e.CancelCommand();
	}
}

/// <summary>
/// Stands a shape behind each text of a document that has the shape’s template as its tag: a bar behind a heading, a button behind
/// a button’s name. Text’s own background has square corners, and a control in the text could not be selected or copied with it.
/// </summary>
public sealed class TextShapes : Panel
{
	public static readonly DependencyProperty ViewerProperty = DependencyProperty.Register(
		nameof(Viewer), typeof(FlowDocumentScrollViewer), typeof(TextShapes));

	/// <summary>The places of the shapes, from the top of the document, and the size and font it had then.</summary>
	private ((Size, string, double) Document, List<Rect> Places) _layout = (default, new());
	private double _scrolled;

	public TextShapes()
	{
		IsHitTestVisible = false;
		// Comes after every change of the text’s place: scrolling, or a new width.
		LayoutUpdated += (s, e) => Update();
	}

	/// <summary>Shows the document.</summary>
	public FlowDocumentScrollViewer? Viewer
	{
		get => (FlowDocumentScrollViewer?)GetValue(ViewerProperty);
		set => SetValue(ViewerProperty, value);
	}

	protected override Size MeasureOverride(Size availableSize)
	{
		foreach (UIElement shape in InternalChildren)
			shape.Measure(availableSize);
		return default;
	}

	protected override Size ArrangeOverride(Size finalSize)
	{
		for (var i = 0; i < InternalChildren.Count; i++)
		{
			var (shape, place) = (InternalChildren[i], Rect.Offset(_layout.Places[i], 0, -_scrolled));
			// A check box can be taller than its line of text: it stands out of the line then, and is not cut.
			var more = Math.Max(0, shape.DesiredSize.Height - place.Height);
			shape.Arrange(new Rect(place.X, place.Y - Math.Floor(more / 2), place.Width, place.Height + more));
		}
		return finalSize;
	}

	private void Update()
	{
		if (!IsVisible || Viewer?.Document is not { } document
			|| Viewer.Template.FindName("PART_ContentHost", Viewer) is not ScrollViewer { Content: FrameworkElement page } scroll)
			return;
		var shown = (new Size(page.ActualWidth, scroll.ExtentHeight), document.FontFamily.Source, document.FontSize);
		if (shown == _layout.Document && scroll.VerticalOffset == _scrolled)
			return;
		_scrolled = scroll.VerticalOffset;
		// WPF takes long to find the places, too long for each step of a scroll.
		if (shown != _layout.Document)
		{
			var texts = Marked(document.Blocks).ToList();
			var fromTop = (Vector)page.TranslatePoint(new Point(0, _scrolled), this);
			_layout = (shown, texts.Select(text => Place(text, page.ActualWidth, fromTop)).ToList());
			if (InternalChildren.Count == 0)
				foreach (var text in texts)
					InternalChildren.Add((UIElement)((DataTemplate)text.Tag).LoadContent());
		}
		InvalidateArrange();
	}

	/// <summary>Where the shape of a text lies: as wide as a name, or with a paragraph’s padding and as wide as the page.</summary>
	private static Rect Place(TextElement text, double pageWidth, Vector move)
	{
		var start = text.ContentStart.GetCharacterRect(LogicalDirection.Forward);
		var end = text.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
		if (start.IsEmpty || end.IsEmpty)
			return default;
		var place = Rect.Union(start, end);
		if (text is Paragraph { Padding: var padding })
		{
			var left = start.Left - padding.Left;
			place = new Rect(left, place.Top - padding.Top, Math.Max(0, pageWidth - 2 * left), place.Height + padding.Top + padding.Bottom);
		}
		place.Offset(move);
		return place;
	}

	/// <summary>The texts that have a shape, in paragraphs and in lists: a paragraph before its names, whose shapes lie on its own.</summary>
	internal static IEnumerable<TextElement> Marked(IEnumerable<Block> blocks) => blocks.SelectMany(block => block switch
	{
		Paragraph paragraph => paragraph.Inlines.Prepend<TextElement>(paragraph).Where(text => text.Tag is DataTemplate),
		List list => list.ListItems.SelectMany(item => Marked(item.Blocks)),
		_ => Enumerable.Empty<TextElement>(),
	});
}
