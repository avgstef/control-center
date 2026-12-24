namespace avgstef.Core.Performance;

/// <summary>The frame rates of a whole session, kept in a table of fixed size however long somebody plays.</summary>
/// <param name="Seconds">How long the game was in front and measured.</param>
public sealed record SessionFrameSummary(int Frames, double Seconds, double Average, double Low1, int Stutters)
{
    public double StuttersPerMinute => Seconds <= 0 ? 0 : Stutters * 60 / Seconds;
}

/// <summary>
/// Collects the pictures of one game during a session. It uses the same rules as <see cref="FrameStatistics"/>: a pause of
/// 1.5 seconds is a loading screen, and a stutter is a picture that took 2.5 times as long as the 30 around it.
/// </summary>
public sealed class SessionFrames
{
    private readonly Dictionary<(int Process, FrameSource Source), Stream> _streams = [];

    public void Add(IReadOnlyList<FrameRecord> records, int process)
    {
        ArgumentNullException.ThrowIfNull(records);
        foreach (var group in records.Where(r => r.Process == process).GroupBy(r => r.Source))
        {
            if (!_streams.TryGetValue((process, group.Key), out var stream))
            {
                _streams[(process, group.Key)] = stream = new Stream();
            }

            stream.Add(group.Select(r => r.Time));
        }
    }

    /// <summary>Another window is in front. Games slow down in the background, so the time until they are back does not count.</summary>
    public void Break()
    {
        foreach (var stream in _streams.Values)
        {
            stream.Break();
        }
    }

    /// <summary>The figures so far, or null when there are too few pictures.</summary>
    public SessionFrameSummary? Summary()
    {
        if (_streams.Count == 0)
        {
            return null;
        }

        // The game is the program with the most pictures, reported by the first part of Windows that saw most of them.
        var game = _streams.GroupBy(s => s.Key.Process).MaxBy(g => g.Max(s => s.Value.Count))!;
        var most = game.Max(s => s.Value.Count);
        return game.OrderBy(s => s.Key.Source).First(s => s.Value.Count * 2 >= most).Value.Summary();
    }

    private sealed class Stream
    {
        private const double FineStep = 0.05;
        private const int FineBins = 2000;
        private const int CoarseBins = 1400;
        private const int Around = 15;

        /// <summary>The parts of Windows report on their own threads, so the newest pictures wait until their order is sure.</summary>
        private const long Settle = TimeSpan.TicksPerMillisecond * 300;

        private readonly int[] _counts = new int[FineBins + CoarseBins];
        private readonly double[] _sums = new double[FineBins + CoarseBins];
        private readonly List<long> _waiting = [];
        private readonly Queue<double> _near = new();
        private double _nearSum;
        private double _total;
        private int _stutters;
        private long _last;

        public int Count { get; private set; }

        public void Add(IEnumerable<long> times)
        {
            _waiting.AddRange(times);
            _waiting.Sort();
            if (_waiting.Count == 0)
            {
                return;
            }

            var until = _waiting[^1] - Settle;
            var ready = _waiting.TakeWhile(t => t <= until).Count();
            Take(ready);
        }

        public void Break()
        {
            Take(_waiting.Count);
            _last = 0;
            _near.Clear();
            _nearSum = 0;
        }

        public SessionFrameSummary? Summary()
        {
            if (Count < 10)
            {
                return null;
            }

            var left = Math.Max(1, (int)Math.Round(Count * 0.01));
            var taken = 0;
            double slowest = 0;
            for (var bin = _counts.Length - 1; bin >= 0 && taken < left; bin--)
            {
                if (_counts[bin] == 0)
                {
                    continue;
                }

                var use = Math.Min(_counts[bin], left - taken);
                slowest += _sums[bin] / _counts[bin] * use;
                taken += use;
            }

            return new SessionFrameSummary(Count, _total / 1000, Count * 1000 / _total, 1000 * taken / slowest, _stutters);
        }

        private void Take(int ready)
        {
            for (var i = 0; i < ready; i++)
            {
                var time = _waiting[i];
                if (_last != 0 && time > _last)
                {
                    One((time - _last) / (double)TimeSpan.TicksPerMillisecond);
                }

                _last = time;
            }

            _waiting.RemoveRange(0, ready);
        }

        private void One(double milliseconds)
        {
            if (milliseconds >= FrameStatistics.Pause)
            {
                _near.Clear();
                _nearSum = 0;
                return;
            }

            var bin = milliseconds < FineBins * FineStep ? (int)(milliseconds / FineStep) : FineBins + (int)(milliseconds - (FineBins * FineStep));
            _counts[Math.Min(bin, _counts.Length - 1)]++;
            _sums[Math.Min(bin, _sums.Length - 1)] += milliseconds;
            _total += milliseconds;
            Count++;

            _near.Enqueue(milliseconds);
            _nearSum += milliseconds;
            if (_near.Count < (Around * 2) + 1)
            {
                return;
            }

            // The picture in the middle is compared with the 15 before and the 15 after it.
            var middle = _near.ElementAt(Around);
            if (middle >= 12 && middle > 2.5 * (_nearSum - middle) / (Around * 2))
            {
                _stutters++;
            }

            _nearSum -= _near.Dequeue();
        }
    }
}
