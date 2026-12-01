using System;
using UnityEngine;

namespace Com.Krackhet.Runtime.Inventory
{
    /// <summary>One item of an <see cref="InventoryItemsAchievementReward"/>: a definition and the positive amount to add.</summary>
    [Serializable]
    public sealed class InventoryItemRewardEntry
    {
        [SerializeField]
        private ItemDefinition _item;

        [Min(1)]
        [SerializeField]
        private int _amount = 1;

        [SerializeField]
        private string _label;

        public ItemDefinition Item => _item;

        public int Amount => _amount;

        public string Label
        {
            get
            {
                if (!string.IsNullOrEmpty(_label))
                {
                    return _label;
                }
                return _amount.ToString();
            }
        }

        public void Grant<T>(T inventory) where T : InventoryBase
        {
            if (inventory == null) return;
            var inventoryItem = inventory.GetItemByDefinition(_item);
            inventory.Add(inventoryItem, _amount);
        }
    }
}