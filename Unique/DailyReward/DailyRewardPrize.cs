using System;
using Com.Krackhet.Runtime.Inventory;
using Com.Krackhet.Unique.Achievements;
using UnityEngine;

namespace Com.Krackhet.Unique.DailyReward
{
    /// <summary>
    /// One daily reward gift: the inventory item granted and its amount.
    /// Games derive a concrete prize to add their own presentation data and
    /// store it in <see cref="DailyRewardCycle"/> via [SerializeReference].
    /// </summary>
    [Serializable]
    public abstract class DailyRewardPrize
    {
        #region Interfaces & Properties
        public InventoryItemRewardEntry ItemRewardEntry => _item;

        public ItemDefinition Item => _item.Item;

        public int Amount => _item.Amount;

        public string Label => _item.Label;

        public virtual bool IsValid => _item != null && _item.Amount > 0;
        #endregion

        #region Serialized Fields
#if UNITY_EDITOR
        [Tooltip("Inventory item granted when this day is claimed.")]
#endif
        [SerializeField]
        protected InventoryItemRewardEntry _item;
        #endregion
    }
}
