using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace JocysCom.AudioMirror;

/// <summary>
/// Windows’ own dialog for choosing a folder, which works as File Explorer does: a path can be typed there. .NET Framework has only
/// the old one, a bare tree.
/// </summary>
internal static class FolderDialog
{
	private const uint PickFolders = 0x20;
	private const uint ForceFileSystem = 0x40;
	private const uint FileSystemPath = 0x80058000;

	/// <summary>The user closed the dialog without choosing: ERROR_CANCELLED.</summary>
	private const int Cancelled = unchecked((int)0x800704C7);

	/// <param name="folder">Where the dialog starts: the nearest folder above it while it is not there.</param>
	/// <returns>The folder chosen, or null when the user cancelled.</returns>
	public static string? Show(Window owner, string title, string folder)
	{
		var dialog = (IFileDialog)new FileOpenDialog();
		dialog.GetOptions(out var options);
		dialog.SetOptions(options | PickFolders | ForceFileSystem);
		dialog.SetTitle(title);
		var start = folder;
		while (start is not null && !Directory.Exists(start))
			start = Path.GetDirectoryName(start);
		if (start is not null && SHCreateItemFromParsingName(start, IntPtr.Zero, typeof(IShellItem).GUID, out var item) >= 0)
			dialog.SetFolder(item);
		var result = dialog.Show(new WindowInteropHelper(owner).Handle);
		if (result == Cancelled)
			return null;
		Marshal.ThrowExceptionForHR(result);
		dialog.GetResult(out var chosen);
		chosen.GetDisplayName(FileSystemPath, out var path);
		return path;
	}

	[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
	private static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, [MarshalAs(UnmanagedType.LPStruct)] Guid iid,
		out IShellItem item);

	[ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
	private class FileOpenDialog
	{
	}

	/// <summary>The methods up to the last one used, in Windows’ order.</summary>
	[ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IFileDialog
	{
		[PreserveSig]
		int Show(IntPtr owner);
		void SetFileTypes(uint count, IntPtr types);
		void SetFileTypeIndex(uint index);
		void GetFileTypeIndex(out uint index);
		void Advise(IntPtr events, out uint cookie);
		void Unadvise(uint cookie);
		void SetOptions(uint options);
		void GetOptions(out uint options);
		void SetDefaultFolder(IShellItem folder);
		void SetFolder(IShellItem folder);
		void GetFolder(out IShellItem folder);
		void GetCurrentSelection(out IShellItem item);
		void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
		void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
		void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
		void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
		void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
		void GetResult(out IShellItem item);
	}

	[ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IShellItem
	{
		void BindToHandler(IntPtr bindContext, ref Guid handler, ref Guid iid, out IntPtr result);
		void GetParent(out IShellItem parent);
		void GetDisplayName(uint kind, [MarshalAs(UnmanagedType.LPWStr)] out string name);
	}
}
