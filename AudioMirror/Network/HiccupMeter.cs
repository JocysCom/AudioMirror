namespace JocysCom.AudioMirror.Network;

/// <summary>
/// Works out the least delay that keeps a listener’s sound whole while its network holds packets up now and then, as when a
/// phone’s Wi-Fi waits for its Bluetooth. The listener’s page reports the delay that would have been just enough for every
/// packet to come in time. One late report or two, which a single hiccup can spoil, are left alone, and so are those of the first
/// seconds; the third within a minute asks for what the longest hiccup needed.
/// </summary>
internal sealed class HiccupMeter
{
	/// <summary>The most delay asked for, in milliseconds: a network that stands still for longer is failing.</summary>
	public const int MostDelay = 500;

	/// <summary>What a page reports when nothing came since its last report: player.js has the same number.</summary>
	public const int NothingCame = short.MinValue;

	/// <summary>
	/// The reports, one a second, left out each time playing starts: a phone still busy with the page holds packets up too, but
	/// not for long.
	/// </summary>
	public const int StartReports = 10;

	/// <summary>
	/// Delays are asked for in steps of this many milliseconds, so that hiccups about as long as each other ask only once: each
	/// new delay is a short gap in the listener’s sound.
	/// </summary>
	private const int Step = 50;

	/// <summary>The late reports within a minute that ask for a delay.</summary>
	private const int LateReports = 3;

	/// <summary>The reports, one a second, after which a listener that needed less counts as calm: ten minutes of sound.</summary>
	private const int CalmReports = 600;

	private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

	private readonly object _lock = new();
	private readonly List<(DateTime Time, int Needed)> _late = new();
	private int _delay;
	private int _leastDelay;
	private int _startReports;
	private int _reports;
	private int _mostNeeded;

	/// <summary>
	/// The listener’s delay, in milliseconds. Playing starts afresh with each one sent, and so does the search for hiccups it does
	/// not ride out.
	/// </summary>
	public int Delay
	{
		get { lock (_lock) return _delay; }
		set
		{
			lock (_lock)
			{
				_delay = value;
				_leastDelay = 0;
				_late.Clear();
				_startReports = 0;
			}
		}
	}

	/// <summary>The delay that the hiccups need, in milliseconds; 0 while the delay the listener has is enough.</summary>
	public int LeastDelay
	{
		get { lock (_lock) return _leastDelay; }
	}

	/// <summary>
	/// The delay that would have been enough for all the sound so far, in milliseconds; null until there was enough of it to tell.
	/// </summary>
	public int? CalmDelay
	{
		get { lock (_lock) return _reports < CalmReports ? null : _mostNeeded == 0 ? 0 : RoundUp(_mostNeeded); }
	}

	/// <summary>Takes the page’s next report.</summary>
	/// <param name="needed">The delay that would have been just enough since the last report, in milliseconds; below 0 when none was.</param>
	/// <param name="now">The time of the report.</param>
	public void Add(int needed, DateTime now)
	{
		// No delay asked for helps with a longer hiccup.
		if (needed == NothingCame || needed > MostDelay)
			return;
		lock (_lock)
		{
			if (_startReports < StartReports)
			{
				_startReports++;
				return;
			}
			_reports++;
			_mostNeeded = Math.Max(_mostNeeded, needed);
			if (needed <= _delay)
				return;
			_late.RemoveAll(l => now - l.Time > Window);
			_late.Add((now, needed));
			if (_late.Count >= LateReports)
				_leastDelay = RoundUp(_late.Max(l => l.Needed));
		}
	}

	/// <summary>The next step up, for a little more than was needed.</summary>
	private static int RoundUp(int needed) => Math.Min(MostDelay, (needed / Step + 1) * Step);
}
