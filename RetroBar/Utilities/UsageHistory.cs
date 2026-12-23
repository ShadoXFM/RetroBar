using System;
using System.Collections.Generic;
using System.Linq;

namespace RetroBar.Utilities
{
    /// <summary>
    /// The readings of one kind of load (the GPU's, the disk's) over the last five minutes, for the graph of its widget: the same as RamHistory,
    /// but one for each kind. Shared by the taskbars (each has a widget): a reading is kept once, by the time it was taken. Only kept in
    /// memory, from when RetroBar started.
    /// </summary>
    public sealed class UsageHistory
    {
        public static readonly TimeSpan Span = TimeSpan.FromMinutes(5);

        public readonly record struct Sample(DateTime Utc, double Value);

        private readonly List<Sample> _samples = new();
        private readonly object _lock = new();

        public void Record(double value, DateTime utc)
        {
            lock (_lock)
            {
                if (_samples.Count > 0 && utc <= _samples[^1].Utc)
                {
                    return;
                }

                _samples.Add(new Sample(utc, value));

                DateTime oldest = DateTime.UtcNow - Span - TimeSpan.FromSeconds(10);
                int stale = _samples.FindLastIndex(sample => sample.Utc < oldest);
                if (stale >= 0)
                {
                    _samples.RemoveRange(0, stale + 1);
                }
            }
        }

        /// <summary>The readings of the last five minutes, oldest first.</summary>
        public Sample[] Last()
        {
            DateTime from = DateTime.UtcNow - Span;
            lock (_lock)
            {
                return _samples.Where(sample => sample.Utc >= from).ToArray();
            }
        }
    }
}
