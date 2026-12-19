using System.IO;
using System.Reflection;

namespace JocysCom.ClassLibrary.Controls;

/// <summary>
/// Audio Mirror’s own part of the <see cref="TrayManager"/> in the folder JocysCom, whose files other programs share: the class is
/// partial, so this part can set its notification area icon without a change there.
/// </summary>
public partial class TrayManager
{
	/// <summary>
	/// Shows the icon’s small frame in the notification area, which draws icons at the small icon size.
	/// <see cref="SetTrayFromWindow"/> loads the large frame, which Windows shrinks there with jagged edges.
	/// </summary>
	public void UseSmallTrayIcon(Assembly assembly, string resourceName = "App.ico")
	{
		var bytes = Helper.FindResource<byte[]>(resourceName, assembly);
		using var stream = new MemoryStream(bytes);
		TrayNotifyIcon.Icon = new System.Drawing.Icon(stream, System.Windows.Forms.SystemInformation.SmallIconSize);
	}
}
