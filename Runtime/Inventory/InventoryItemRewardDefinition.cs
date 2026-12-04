using System.Collections.Generic;
using UnityEngine;

namespace Com.Krackhet.Runtime.Inventory
{
    [CreateAssetMenu(
        fileName = "InventoryItemRewardDefinition",
        menuName = "Krackhet/Inventory/Inventory Item Reward Definition",
        order = 0
    )]
    public class InventoryItemRewardDefinition : ScriptableObject
    {
        [SerializeField]
        private List<InventoryItemRewardEntry> _rewards;

        public IReadOnlyList<InventoryItemRewardEntry> Rewards => _rewards;
    }
}