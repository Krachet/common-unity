using System;
using System.Collections.Generic;
using System.Threading;
using Com.Krackhet.Runtime.Pattern.Singleton;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Com.Krackhet.Runtime.Inventory
{
    public interface IInventoryManager
    {
        InventoryBase Inventory { get; }
        ItemCatalog Catalog { get; }

        void SaveInventory();
        void LoadInventory();
    }

    /// <summary>
    /// Scene entry point for the inventory. Creates the game's inventory in
    /// InitializeAsync, seeds it from the catalog and exposes it to game code.
    /// </summary>
    public abstract class InventoryManagerBase<TSelf, TInventory> : Singleton<TSelf>, IInventoryManager
        where TSelf : InventoryManagerBase<TSelf, TInventory>
        where TInventory : InventoryBase
    {
        #region Constants
        private const string LogTag = "[Inventory]";
        #endregion

        #region Events & Delegates
        /// <summary>Raised after a runtime item's amount changes.</summary>
        public event Action<InventoryItem> Changed;
        #endregion

        #region Interfaces & Properties
        public ItemCatalog Catalog => _catalog;

        public TInventory Inventory { get; private set; }

        public bool IsInitialized => Inventory != null && Inventory.IsInitialized;

        InventoryBase IInventoryManager.Inventory => Inventory;
        #endregion

        #region Serialized Fields
#if UNITY_EDITOR
        [Tooltip("Every item in the game. Each starts at its starting amount.")]
#endif
        [SerializeField]
        private ItemCatalog _catalog;
        #endregion

        #region Unity Callbacks
        protected override void OnDestroy()
        {
            if (Inventory != null)
            {
                Inventory.Changed -= HandleInventoryChanged;
            }

            base.OnDestroy();
        }
        #endregion

        #region Public Methods
        /// <summary>
        /// Creates and seeds the inventory. Safe to call more than once; later calls return immediately.
        /// </summary>
        public UniTask InitializeAsync(
            IProgress<float> progress = null,
            CancellationToken cancellationToken = default
        )
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!IsInitialized)
            {
                Inventory = CreateInventory();
                Inventory.Initialize(_catalog);
                Inventory.Changed += HandleInventoryChanged;
                LoadInventory();
            }

            progress?.Report(1f);
            return UniTask.CompletedTask;
        }

        public InventoryItem GetItemByDefinition(ItemDefinition definition)
        {
            return EnsureInitialized() ? Inventory.GetItemByDefinition(definition) : null;
        }

        public InventoryItem GetItemById(string id)
        {
            return EnsureInitialized() ? Inventory.GetItemById(id) : null;
        }

        public InventoryItem GetItemByType<TDefinition>()
            where TDefinition : ItemDefinition
        {
            return EnsureInitialized() ? Inventory.GetItemByType<TDefinition>() : null;
        }

        public List<InventoryItem> GetItemsByType<TDefinition>()
            where TDefinition : ItemDefinition
        {
            return EnsureInitialized()
                ? Inventory.GetItemsByType<TDefinition>()
                : new List<InventoryItem>();
        }

        public InventoryItem GetOwnedItemByType<TDefinition>()
            where TDefinition : ItemDefinition
        {
            return EnsureInitialized() ? Inventory.GetOwnedItemByType<TDefinition>() : null;
        }

        public List<InventoryItem> GetOwnedItemsByType<TDefinition>()
            where TDefinition : ItemDefinition
        {
            return EnsureInitialized()
                ? Inventory.GetOwnedItemsByType<TDefinition>()
                : new List<InventoryItem>();
        }

        public int GetItemCount()
        {
            return EnsureInitialized() ? Inventory.GetItemCount() : 0;
        }

        public int GetItemCount<TDefinition>() where TDefinition : ItemDefinition
        {
            return EnsureInitialized() ? Inventory.GetItemCount<TDefinition>() : 0;
        }

        public int GetOwnedItemCount()
        {
            return EnsureInitialized() ? Inventory.GetOwnedItemCount() : 0;
        }

        public int GetOwnedItemCount<TDefinition>()
            where TDefinition : ItemDefinition
        {
            return EnsureInitialized() ? Inventory.GetOwnedItemCount<TDefinition>() : 0;
        }

        public bool Has(InventoryItem item, int amount = 1)
        {
            return EnsureInitialized() && Inventory.Has(item, amount);
        }

        public bool Add(InventoryItem item, int amount)
        {
            return EnsureInitialized() && Inventory.Add(item, amount);
        }

        public bool Remove(InventoryItem item, int amount)
        {
            return EnsureInitialized() && Inventory.Remove(item, amount);
        }

        /// <summary>
        /// Adds one reward entry to the inventory. Returns false, without throwing, when the
        /// entry, its definition or its runtime item is missing, or the inventory rejects the add.
        /// </summary>
        public virtual bool Grant(InventoryItemRewardEntry reward)
        {
            if (reward == null || reward.Item == null)
            {
                Debug.LogWarning($"{LogTag} Grant ignored: reward or its item definition is null.", this);
                return false;
            }

            InventoryItem item = GetItemByDefinition(reward.Item);
            if (item == null)
            {
                if (IsInitialized)
                {
                    Debug.LogWarning(
                        $"{LogTag} Grant ignored: '{reward.Item.name}' is not in the inventory catalog.",
                        this
                    );
                }

                return false;
            }

            return Add(item, reward.Amount);
        }

        public void SaveInventory()
        {
            if (!IsInitialized)
            {
                return;
            }

            InventorySaveModule saveModule = GetInventorySaveModule();
            if (saveModule == null)
            {
                return;
            }

            foreach (InventoryItem item in Inventory.Items)
            {
                saveModule.SetAmount(item.Definition.ItemId, item.Amount);
            }

            OnSaveInventory(saveModule);
        }

        public void LoadInventory()
        {
            if (!IsInitialized)
            {
                return;
            }

            InventorySaveModule saveModule = GetInventorySaveModule();
            if (saveModule == null)
            {
                return;
            }

            foreach (InventoryItem item in Inventory.Items)
            {
                if (saveModule.TryGetItem(item.Definition.ItemId, out InventoryItemSaveData saveData)
                    && saveData != null)
                {
                    item.SetAmount(saveData.Amount);
                }
            }

            OnLoadInventory(saveModule);
        }
        #endregion

        #region Protected Methods
        /// <summary>Creates the game-specific inventory instance.</summary>
        protected abstract TInventory CreateInventory();

        /// <summary>Returns the save module used by the game inventory.</summary>
        protected abstract InventorySaveModule GetInventorySaveModule();

        /// <summary>Saves game-specific runtime inventory state after item amounts.</summary>
        protected virtual void OnSaveInventory(InventorySaveModule saveModule)
        {
        }

        /// <summary>Loads game-specific runtime inventory state after item amounts.</summary>
        protected virtual void OnLoadInventory(InventorySaveModule saveModule)
        {
        }
        #endregion

        #region Private Methods
        private bool EnsureInitialized()
        {
            if (IsInitialized) return true;

            Debug.LogError($"{LogTag} Used before InitializeAsync completed.", this);
            return false;
        }

        private void HandleInventoryChanged(InventoryItem item)
        {
            Changed?.Invoke(item);
        }
        #endregion
    }
}
