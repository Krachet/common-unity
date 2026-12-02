using System;

namespace Com.Krackhet.Unique.DailyReward
{
    /// <summary>
    /// One daily reward gift. The shared layer only needs a display label and a
    /// validity check; games derive a concrete prize that owns the actual reward
    /// payload (and presentation data) and grant it from their manager.
    /// Stored in <see cref="DailyRewardCycle"/> via [SerializeReference].
    /// </summary>
    [Serializable]
    public abstract class DailyRewardPrize
    {
        #region Interfaces & Properties
        /// <summary>Short text shown on the day entry (e.g. the amount).</summary>
        public abstract string Label { get; }

        /// <summary>False when the prize cannot be granted; the day is then kept.</summary>
        public abstract bool IsValid { get; }
        #endregion
    }
}
