using System;
using System.Collections.Generic;
using System.Linq;

namespace EDEngineer.Models.Utils.Collections
{
    /// <summary>
    /// Sorted observable list of key/value pairs with dictionary semantics.
    ///
    /// The original implementation resolved every lookup (indexer, ContainsKey) with a linear scan
    /// over the list, and IncrementCargo does three of those per journal event. A hash index is now
    /// maintained alongside the list so lookups are O(1).
    /// </summary>
    public class SortedObservableDictionary<TKey, TValue> : SortedObservableCollection<KeyValuePair<TKey, TValue>>, ISimpleDictionary<TKey, TValue>
    {
        private readonly Dictionary<TKey, TValue> index = new Dictionary<TKey, TValue>();

        public SortedObservableDictionary(Func<KeyValuePair<TKey, TValue>, KeyValuePair<TKey, TValue>, int> comparer)
            : base(comparer)
        {
        }

        public TValue this[TKey key]
        {
            get
            {
                if (index.TryGetValue(key, out var value))
                {
                    return value;
                }

                throw new InvalidOperationException($"Unknown key : {key}");
            }
            set
            {
                if (!index.ContainsKey(key))
                {
                    Add(new KeyValuePair<TKey, TValue>(key, value));
                    return;
                }

                var comparer = EqualityComparer<TKey>.Default;
                for (var i = 0; i < Items.Count; i++)
                {
                    if (comparer.Equals(Items[i].Key, key))
                    {
                        this[i] = new KeyValuePair<TKey, TValue>(key, value);
                        return;
                    }
                }
            }
        }

        public bool TryGetValue(TKey key, out TValue value) => index.TryGetValue(key, out value);

        public IEnumerable<TKey> Keys => this.Select(kv => kv.Key);
        public IEnumerable<TValue> Values => this.Select(kv => kv.Value);

        public bool ContainsKey(TKey key)
        {
            return key != null && index.ContainsKey(key);
        }

        protected override void InsertItem(int a, KeyValuePair<TKey, TValue> item)
        {
            base.InsertItem(a, item);
            index[item.Key] = item.Value;
        }

        protected override void SetItem(int i, KeyValuePair<TKey, TValue> item)
        {
            var old = Items[i];
            base.SetItem(i, item);
            if (!EqualityComparer<TKey>.Default.Equals(old.Key, item.Key))
            {
                index.Remove(old.Key);
            }

            index[item.Key] = item.Value;
        }

        protected override void RemoveItem(int i)
        {
            var old = Items[i];
            base.RemoveItem(i);
            index.Remove(old.Key);
        }

        protected override void ClearItems()
        {
            base.ClearItems();
            index.Clear();
        }
    }
}
