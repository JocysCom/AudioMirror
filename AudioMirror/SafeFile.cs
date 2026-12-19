using System.IO;

namespace JocysCom.AudioMirror;

/// <summary>Writes a file in one step: whatever ends the writing, the file has either its old content or all of the new.</summary>
internal static class SafeFile
{
	/// <param name="path">The file, in a folder that exists.</param>
	/// <param name="write">Writes the whole new content.</param>
	public static void Write(string path, Action<Stream> write)
	{
		var temporary = path + ".tmp";
		using (var stream = File.Create(temporary))
		{
			write(stream);
			// Windows may write it to the disk much later: a crash of the PC before that would leave the file empty.
			stream.Flush(flushToDisk: true);
		}
		if (File.Exists(path))
			File.Replace(temporary, path, null);
		else
			File.Move(temporary, path);
	}
}
