using System.Diagnostics;

namespace JocysCom.AudioMirror;

/// <summary>
/// The time for telling how long ago something was: it only goes forward, also while the PC sleeps. The PC’s own clock can be set back,
/// as when Windows corrects it, and a wait by it would then last longer.
/// </summary>
internal static class SteadyClock
{
	private static readonly DateTime Start = DateTime.UtcNow;
	private static readonly Stopwatch SinceStart = Stopwatch.StartNew();

	/// <summary>The time in UTC, by the PC’s clock when Audio Mirror started and steady from then on.</summary>
	public static DateTime UtcNow => Start + SinceStart.Elapsed;
}
