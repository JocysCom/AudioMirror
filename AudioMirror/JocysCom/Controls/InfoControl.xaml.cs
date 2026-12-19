#nullable disable

using JocysCom.ClassLibrary.Controls.Themes;
using System;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace JocysCom.ClassLibrary.Controls
{
	/// <summary>
	/// Interaction logic for InfoControl.xaml
	/// </summary>
	/// <remarks>
	/// The text can be selected and copied. So that the mouse can reach it, an element’s help shows once the mouse rests on the
	/// element, not when the mouse only crosses it on its way to the text, and stays for a moment after the mouse has left.
	/// Help and messages both stay while the mouse is on them.
	/// </remarks>
	public partial class InfoControl : UserControl
	{


		public InfoControl()
		{
			InitHelper.InitTimer(this, InitializeComponent);
			if (ControlsHelper.IsDesignMode(this))
				return;
			// Get assemblies which will be used to select default (fists) and search for resources.
			var assembly = Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
			//var company = ((AssemblyCompanyAttribute)Attribute.GetCustomAttribute(assembly, typeof(AssemblyCompanyAttribute)))?.Company;
			var product = ((AssemblyProductAttribute)Attribute.GetCustomAttribute(assembly, typeof(AssemblyProductAttribute)))?.Product;
			var description = ((AssemblyDescriptionAttribute)Attribute.GetCustomAttribute(assembly, typeof(AssemblyDescriptionAttribute)))?.Description;
			DefaultHead = product;
			DefaultBody = description;
			Reset();
			CreateBusyIconAnimation();
			// InitRotation();
			HelpProvider.OnMouseEnter += HelpProvider_OnMouseEnter;
			HelpProvider.OnMouseLeave += HelpProvider_OnMouseLeave;
			_Timer.Tick += Timer_Tick;
		}

		public DoubleAnimationUsingKeyFrames animationBusyIcon = new DoubleAnimationUsingKeyFrames();
		public Storyboard storyboardBusyIcon = new Storyboard();
		private void CreateBusyIconAnimation()
		{
			// Animation properties.
			Storyboard.SetTarget(animationBusyIcon, BusyIcon);
			Storyboard.SetTargetProperty(animationBusyIcon, new PropertyPath("(UIElement.RenderTransform).(RotateTransform.Angle)"));
			animationBusyIcon.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0))));
			animationBusyIcon.KeyFrames.Add(new LinearDoubleKeyFrame(360, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(6))));
			// Storyboard properties.
			storyboardBusyIcon.RepeatBehavior = RepeatBehavior.Forever;
			storyboardBusyIcon.Children.Add(animationBusyIcon);
		}

		private void HelpProvider_OnMouseEnter(object sender, EventArgs e)
		{
			var control = (UIElement)sender;
			var head = HelpProvider.GetHelpHead(control);
			var body = HelpProvider.GetHelpBody(control, BodyMaxLength, true);
			var image = HelpProvider.GetHelpImage(control);
			ShowHelp(head, body, image);
		}
		public int BodyMaxLength { get; set; } = int.MaxValue;

		private void HelpProvider_OnMouseLeave(object sender, EventArgs e)
		{
			HideHelp();
		}

		public InfoHelpProvider HelpProvider { get; set; } = new InfoHelpProvider();

		#region ■ Show Help

		/// <summary>How long the mouse rests on an element before its help shows.</summary>
		private static readonly TimeSpan RestTime = TimeSpan.FromSeconds(0.2);

		/// <summary>
		/// How long help stays once the mouse has left, and how long the mouse rests on an element to replace selected text.
		/// </summary>
		private static readonly TimeSpan KeepTime = TimeSpan.FromSeconds(2);

		private readonly DispatcherTimer _Timer = new DispatcherTimer();

		/// <summary>Where the mouse was at the last tick.</summary>
		private Point _MousePosition;

		/// <summary>The help of the element the mouse is on, or null.</summary>
		private (string Head, string Body, MessageBoxImage Image)? _Help;

		/// <summary>The title of the next text: the name of what the mouse is on, the program’s own, or null for the default.</summary>
		private string _Head;

		/// <summary>When the text may go back to the default by itself, or null when it stays until another text takes its place.</summary>
		private DateTime? _ExpiresAt;

		private bool HasSelection => BodyLabel.IsKeyboardFocused && BodyLabel.SelectionLength > 0;

		/// <summary>
		/// Shows the help of the element the mouse has come to, once the mouse rests there. The elements of
		/// <see cref="HelpProvider"/> need no call.
		/// </summary>
		public void ShowHelp(string head, string body, MessageBoxImage image = MessageBoxImage.Information)
		{
			_Help = (head, body, image);
			_Head = head;
			StartTimer(HasSelection ? KeepTime : RestTime);
		}

		/// <summary>Takes the help away in a moment, once the mouse has left its element.</summary>
		public void HideHelp()
		{
			_Help = null;
			_Head = null;
			StartTimer(KeepTime);
		}

		protected override void OnMouseEnter(MouseEventArgs e)
		{
			base.OnMouseEnter(e);
			// The text stays while the mouse is on it.
			_Timer.Stop();
		}

		protected override void OnMouseLeave(MouseEventArgs e)
		{
			base.OnMouseLeave(e);
			StartTimer(KeepTime);
		}

		private void StartTimer(TimeSpan interval)
		{
			_MousePosition = Mouse.GetPosition(this);
			_Timer.Stop();
			_Timer.Interval = interval;
			_Timer.Start();
		}

		/// <summary>
		/// Shows the help of the element the mouse rests on, or the default text again, once the text shown is no longer read,
		/// selected or copied.
		/// </summary>
		private void Timer_Tick(object sender, EventArgs e)
		{
			_Timer.Interval = RestTime;
			var moved = Mouse.GetPosition(this) - _MousePosition;
			_MousePosition += moved;
			var wait = _Help is null
				? HasSelection || DateTime.UtcNow < _ExpiresAt
				: moved.Length > SystemParameters.MouseHoverWidth;
			if (wait || BodyLabel.ContextMenu?.IsOpen == true)
				return;
			_Timer.Stop();
			if (_Help != null)
			{
				SetHead(_Help.Value.Head);
				SetBody(_Help.Value.Image, _Help.Value.Body);
				_ExpiresAt = DateTime.UtcNow;
			}
			else if (_ExpiresAt != null)
			{
				Reset();
			}
		}

		#endregion

		#region ■ Properties

		public string DefaultHead { get; set; }
		public string DefaultBody { get; set; }

		public object RightIconContent
		{
			get => RightIcon.GetValue(ContentProperty);
			set => RightIcon.SetValue(ContentProperty, value);
		}

		object _Image;

		public void SetImage(object resource)
		{
			_Image = resource;
			RightIcon.Content = _Image;
		}

		#endregion

		#region Set Text

		public void Reset()
		{
			SetHead(DefaultHead);
			SetBodyInfo(DefaultBody);
		}

		public void SetTitle(string format, params object[] args)
		{
			var win = System.Windows.Window.GetWindow(this);
			if (win is null)
				return;
			win.Title = (args.Length == 0)
				? format
				: string.Format(format, args);
		}

		public void SetHead(string format, params object[] args)
		{
			// Apply format.
			if (format is null)
				format = DefaultHead;
			else if (args.Length > 0)
				format = string.Format(format, args);
			_Head = format;
			if (HeadLabel.Content as string != format)
				HeadLabel.Content = format;
		}

		public void SetBodyError(string content, params object[] args)
		{
			// Apply format.
			if (content is null)
				content = DefaultBody;
			else if (args.Length > 0)
				content = string.Format(content, args);
			// Set info with time.
			SetBody(MessageBoxImage.Error, "{0: yyyy-MM-dd HH:mm:ss}: {1}", DateTime.Now, content);
		}

		public void SetBodyInfo(string content, params object[] args)
		{
			// Apply format.
			if (content is null)
				content = DefaultBody;
			else if (args.Length > 0)
				content = string.Format(content, args);
			// Set info with time.
			SetBody(MessageBoxImage.Information, content);
		}

		/// <summary>Shows a message for as long as it takes to read, and while the mouse is on it.</summary>
		public void SetWithTimeout(MessageBoxImage image, string content = null, params object[] args)
		{
			SetBody(image, content, args);
			// The average minimal reading speed for adults is 16 characters per second.
			// Use reading speed for adults as 14 characters per second.
			// Add 4 extra seconds for realization and focus.
			var waitTime = TimeSpan.FromSeconds(4 + BodyLabel.Text.Length / 14.0);
			_ExpiresAt = DateTime.UtcNow + waitTime;
			if (!IsMouseOver)
				StartTimer(waitTime);
		}

		/// <summary>Shows a text until another takes its place.</summary>
		public void SetBody(MessageBoxImage image, string content = null, params object[] args)
		{
			if (content is null)
				content = DefaultBody;
			else if (args.Length > 0)
				content = string.Format(content, args);
			_Timer.Stop();
			_ExpiresAt = null;
			SetHead(_Head);
			BodyLabel.Text = content;
			// Set body color and icon.
			switch (image)
			{
				case MessageBoxImage.Error:
					BodyLabel.SetResourceReference(ForegroundProperty, "ForegroundWarning");
					LeftIcon.Content = Icons.Current[Icons.Icon_Error];
					break;
				case MessageBoxImage.Question:
					BodyLabel.Foreground = new SolidColorBrush(Colors.DarkBlue);
					LeftIcon.Content = Icons.Current[Icons.Icon_Question];
					break;
				case MessageBoxImage.Warning:
					BodyLabel.Foreground = new SolidColorBrush(Colors.DarkOrange);
					LeftIcon.Content = Icons.Current[Icons.Icon_Warning];
					break;
				default:
					// The theme's text colour.
					BodyLabel.ClearValue(ForegroundProperty);
					LeftIcon.Content = Icons.Current[Icons.Icon_Information];
					break;
			}
		}

		#endregion

		#region Task and Rotating Icon

		private readonly object TasksLock = new object();
		public readonly BindingList<object> Tasks = new BindingList<object>();

		/// <summary>Activate busy spinner.</summary>
		public void AddTask(object name)
		{
			lock (TasksLock)
			{
				if (!Tasks.Contains(name))
					Tasks.Add(name);
				UpdateIcon();
			}
		}

		/// <summary>Deactivate busy spinner if all tasks are gone.</summary>
		public void RemoveTask(object name)
		{
			lock (TasksLock)
			{
				if (Tasks.Contains(name))
					Tasks.Remove(name);
				UpdateIcon();
			}
		}

		public void UpdateIcon()
		{
			Dispatcher.Invoke(() =>
			{
				BusyCount.Content = Tasks.Count > 1 ? $"{Tasks.Count}" : "";
				if (Tasks.Count > 0)
				{
					BusyIcon.Visibility = Visibility.Visible;
					RightIcon.Visibility = Visibility.Hidden;
					storyboardBusyIcon.Begin();
				}
				else
				{
					// Not Pause: a paused animation would still keep the processor busy.
					storyboardBusyIcon.Stop();
					BusyIcon.Visibility = Visibility.Hidden;
					RightIcon.Visibility = Visibility.Visible;
				}
			});
		}

		#endregion

		private void UserControl_Loaded(object sender, RoutedEventArgs e)
		{
			if (!ControlsHelper.AllowLoad(this))
				return;
			// The theme carried here is for a window without one. A window with a theme gives its own, dark or light, which
			// the copy here would hide; the icons stay.
			if ((Parent as FrameworkElement)?.TryFindResource("BackgroundWhite") != null)
			{
				var theme = Resources.MergedDictionaries.FirstOrDefault(x => x.Source?.OriginalString.EndsWith("Themes/Default.xaml") == true);
				if (theme != null)
					Resources.MergedDictionaries.Remove(theme);
			}
		}

		private void UserControl_Unloaded(object sender, RoutedEventArgs e)
		{
			if (!ControlsHelper.AllowUnload(this))
				return;
			_Image = null;
		}

	}
}
