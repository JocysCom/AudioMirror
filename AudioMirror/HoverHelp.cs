using System.Windows;
using System.Windows.Automation;
using JocysCom.ClassLibrary.Controls;

namespace JocysCom.AudioMirror;

/// <summary>Hover help: what the info panel at the top of the window says about the control that the mouse is on.</summary>
internal static class HoverHelp
{
	/// <summary>
	/// Gives controls, such as a box and its label, a title and a description for the info panel, and screen readers the same
	/// description, as the panel follows only the mouse. Each control’s name for screen readers is its text, or is in the markup.
	/// </summary>
	public static void Add(this InfoHelpProvider help, string head, string body, params FrameworkElement[] controls)
	{
		foreach (var control in controls)
		{
			help.Add(control, head, body);
			AutomationProperties.SetHelpText(control, body);
		}
	}
}
