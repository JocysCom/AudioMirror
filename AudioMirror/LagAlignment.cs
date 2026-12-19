namespace JocysCom.AudioMirror;

/// <summary>How the sound of the playing devices and listeners goes with the picture in a video player.</summary>
internal enum PlayerFit
{
	/// <summary>Nothing plays.</summary>
	Unknown,

	/// <summary>Each is heard with the picture, and the player’s audio delay is no longer than they need.</summary>
	InSync,

	/// <summary>Each is heard with the picture, and the audio delay is longer than they need: there is room for a slower one.</summary>
	Longer,

	/// <summary>One is heard too early or too late, or has no lag, so that nobody knows when it is heard.</summary>
	OutOfSync,
}

/// <summary>
/// Lines the devices’ and listeners’ sound up with the picture in video players, by their measured lags and the players’ audio
/// delay. A player times its picture by the source’s clock, which counts neither a device’s lag nor a copy’s buffer and delay.
/// Its audio delay makes the picture wait, and each device’s own delay makes the device wait for as long. So no device’s delay
/// depends on another device, and nothing changes when one comes or goes, as long as the players wait long enough for each.
/// The audio delay is a number below 0, as players count it: -600 is longer than -180, so the shortest one is the largest number.
/// </summary>
internal static class LagAlignment
{
	/// <summary>The longest lag lined up, in milliseconds: old Bluetooth headphones on a phone’s browser can take over a second.</summary>
	public const int MostLagMilliseconds = 2000;

	/// <summary>
	/// The longest delay: for a device whose own lag is 0 to wait for the slowest listener, which may need a delay of its own too.
	/// </summary>
	public const int MostDelayMilliseconds = MostLagMilliseconds + Network.HiccupMeter.MostDelay;

	/// <summary>
	/// About how much later than the source a copy plays with no delay of its own: the buffer that keeps it from running dry. With
	/// Windows’ usual periods of 10 ms that is 24 ms, from which it strays by a few (see <see cref="Audio.QueueController"/>).
	/// </summary>
	public const int CopyMilliseconds = 25;

	/// <summary>
	/// How long before the picture the sound can be heard, in milliseconds, before most people notice: ITU-R BT.1359 finds sound
	/// ahead of the picture detectable from about 45 ms.
	/// </summary>
	public const int NoticeableEarlyMilliseconds = 45;

	/// <summary>How long after the picture the sound can be heard before most people notice: from about 125 ms, by ITU-R BT.1359.</summary>
	public const int NoticeableLateMilliseconds = 125;

	/// <summary>
	/// How long after the source’s clock plays a sound the device or listener is due to play it, in milliseconds: its lag counts
	/// from then. A listener’s lag counts the network and its own buffer too.
	/// </summary>
	public static int PlaysAfter(DeviceItem item) => item.IsSource ? 0 : Offset(item, null) + item.DelayMilliseconds;

	/// <summary>
	/// How long after the source’s clock plays a sound the device or listener is heard, in milliseconds; null while its lag
	/// is not measured.
	/// </summary>
	public static int? HeardAfter(DeviceItem item) => PlaysAfter(item) + item.LagMilliseconds;

	/// <summary>
	/// How long after the picture the device or listener is heard while video players have this audio delay, in milliseconds:
	/// below 0, the sound comes first. Null while it does not play, is a silent source, or its lag is not measured.
	/// </summary>
	public static int? Sync(DeviceItem item, int playerDelay) => IsPlaying(item) ? HeardAfter(item) + playerDelay : null;

	/// <summary>Whether most people notice the sound this far from the picture: more than 45 ms before it, or 125 ms after it.</summary>
	public static bool IsNoticeable(int sync) => sync < -NoticeableEarlyMilliseconds || sync > NoticeableLateMilliseconds;

	/// <summary>
	/// Whether the device or listener plays for someone: the source does unless it is silent, and so does each one Enabled, but
	/// not a listener while it is away.
	/// </summary>
	public static bool IsPlaying(DeviceItem item) => !item.IsAway && item.Status is DeviceStatus.Source or DeviceStatus.Enabled;

	/// <summary>
	/// The delay for every enabled copy and listener with a lag, to be heard with the picture while video players have this audio
	/// delay. One too slow for it gets the least it can have, and is heard late; nothing can delay the source.
	/// </summary>
	public static List<(DeviceItem Item, int Delay)> Align(IEnumerable<DeviceItem> items, int playerDelay)
		=> Measured(items).Where(i => !i.IsSource).Select(i => (i, DelayWith(i, playerDelay, null))).ToList();

	/// <summary>
	/// The least audio delay that lets every playing device and listener with a lag be heard with the picture, in milliseconds:
	/// minus how long after the source’s clock the slowest of them is heard. Null while none has a lag.
	/// </summary>
	/// <param name="source">The device to count as the source, whether it is the source now or not; null when none of the items is.</param>
	public static int? ShortestPlayerDelay(IEnumerable<DeviceItem> items, DeviceItem? source)
		=> -Measured(items).Max(i => Offset(i, source) + i.LagMilliseconds + i.LeastDelayMilliseconds);

	/// <summary>How the playing devices and listeners go with the picture, with the delays they have, in a player with this audio delay.</summary>
	public static PlayerFit Check(IReadOnlyList<DeviceItem> items, int playerDelay)
	{
		var syncs = items.Where(IsPlaying).Select(i => Sync(i, playerDelay)).ToList();
		return syncs.Count == 0 ? PlayerFit.Unknown
			: syncs.Any(s => s is null || IsNoticeable(s.Value)) ? PlayerFit.OutOfSync
			: IsLonger(items, Source(items), playerDelay) ? PlayerFit.Longer
			: PlayerFit.InSync;
	}

	/// <summary>Whether the audio delay is noticeably longer than the playing devices and listeners need, if this device were the source.</summary>
	private static bool IsLonger(IEnumerable<DeviceItem> items, DeviceItem? source, int playerDelay)
		=> playerDelay < ShortestPlayerDelay(items, source) - NoticeableEarlyMilliseconds;

	/// <summary>
	/// Whether every playing device and listener with a lag would be heard with the picture in a player, and so with the others:
	/// at most 45 ms from it, before or after. Stricter than <see cref="IsNoticeable"/>, which lets a sound be 125 ms late, as it
	/// decides what CONFIGURE may leave as it is. One without a lag is left out: nobody knows when it is heard.
	/// </summary>
	/// <param name="source">The device that would be the source.</param>
	/// <param name="linedUpWith">The audio delay that they would be lined up with.</param>
	/// <param name="playerDelay">The audio delay that the player has.</param>
	public static bool Suits(IEnumerable<DeviceItem> items, DeviceItem? source, int linedUpWith, int playerDelay)
		=> Measured(items).All(i => Math.Abs(SyncWith(i, source, linedUpWith, playerDelay)) <= NoticeableEarlyMilliseconds);

	/// <summary>
	/// The device to make the source: the one that is, while nobody hears it, its lag is not known, or it is as slow as any other.
	/// Otherwise the slowest playing device: nothing can delay the source, so a faster one is heard too early. Null for listeners
	/// alone.
	/// </summary>
	/// <param name="fixedDelay">
	/// The audio delay that stays, whatever the devices need: the source is then one that leaves the fewest of them out of sync,
	/// and the one that is stays while no other leaves fewer. Null for a delay that goes with the source.
	/// </param>
	public static DeviceItem? RecommendedSource(IReadOnlyList<DeviceItem> items, int? fixedDelay = null)
	{
		var source = Source(items);
		if (source is not { Status: DeviceStatus.Source, LagMilliseconds: not null })
			return source;
		var slowestFirst = Measured(items).Where(i => !i.IsListener)
			.OrderByDescending(i => i.LagMilliseconds)
			.ThenByDescending(i => i.IsSource)
			.ToList();
		if (fixedDelay is { } delay)
			return slowestFirst.OrderBy(d => OutOfSync(items, d, delay).Count)
				.ThenByDescending(d => d.IsSource)
				// A device too slow for the delay is late as a copy too: the source is one that the delay suits.
				.ThenBy(d => OutOfSync(items, d, delay).Contains(d))
				.First();
		var least = ShortestPlayerDelay(items, source)!.Value;
		return Suits(items, source, least, least) ? source : slowestFirst.First();
	}

	/// <summary>
	/// The source and the audio delay for video players with which every playing device and listener with a lag is heard with the
	/// picture: those there are now while they suit, so that as little as possible changes. Null while none has a lag. Only a
	/// listener slower than every device can still leave the source early: a listener cannot be the source.
	/// </summary>
	/// <param name="playerDelay">The audio delay that they are lined up with now; null for none yet.</param>
	/// <param name="isFixed">The audio delay is the user’s own: it stays, however many devices it leaves out of sync.</param>
	/// <param name="shortest">One that is not fixed stays only while it is no longer than they need.</param>
	public static (DeviceItem? Source, int PlayerDelay)? Plan(IReadOnlyList<DeviceItem> items, int? playerDelay, bool isFixed = false,
		bool shortest = false)
	{
		if (isFixed && playerDelay is { } kept)
			return (RecommendedSource(items, kept), kept);
		var recommended = RecommendedSource(items);
		if (ShortestPlayerDelay(items, recommended) is not { } least)
			return null;
		foreach (var source in new[] { Source(items), recommended })
		{
			if (playerDelay is { } delay && Suits(items, source, delay, delay) && !(shortest && IsLonger(items, source, delay)))
				return (source, delay);
		}
		return (recommended, least);
	}

	private static DeviceItem? Source(IEnumerable<DeviceItem> items) => items.FirstOrDefault(i => i.IsSource);

	/// <summary>The devices and listeners that play and have a lag.</summary>
	private static IEnumerable<DeviceItem> Measured(IEnumerable<DeviceItem> items)
		=> items.Where(i => IsPlaying(i) && i.LagMilliseconds is not null);

	/// <summary>The playing devices and listeners with a lag that most people would notice out of sync, if this device were the source.</summary>
	private static List<DeviceItem> OutOfSync(IEnumerable<DeviceItem> items, DeviceItem source, int playerDelay)
		=> Measured(items).Where(i => IsNoticeable(SyncWith(i, source, playerDelay, playerDelay))).ToList();

	/// <summary>
	/// How long after the picture a device or listener with a lag would be heard, if <paramref name="source"/> were the source and
	/// all were lined up with <paramref name="linedUpWith"/>.
	/// </summary>
	private static int SyncWith(DeviceItem item, DeviceItem? source, int linedUpWith, int playerDelay)
		=> Offset(item, source) + item.LagMilliseconds!.Value + (item == source ? 0 : DelayWith(item, linedUpWith, source)) + playerDelay;

	/// <summary>How much later than the source a device or listener plays with no delay of its own: a copy by its buffer.</summary>
	private static int Offset(DeviceItem item, DeviceItem? source) => item == source || item.IsListener ? 0 : CopyMilliseconds;

	/// <summary>The delay with which a copy or listener that has a lag is heard with the picture, or as near to it as it can be.</summary>
	private static int DelayWith(DeviceItem item, int playerDelay, DeviceItem? source)
		=> Math.Max(item.LeastDelayMilliseconds, Math.Min(MostDelayMilliseconds,
			-playerDelay - Offset(item, source) - item.LagMilliseconds!.Value));
}
