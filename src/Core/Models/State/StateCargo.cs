using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using EDEngineer.Models.Utils.Collections;

namespace EDEngineer.Models.State
{
    using Comparer = Func<KeyValuePair<string, Entry>, KeyValuePair<string, Entry>, int>;

    public class StateCargo : INotifyPropertyChanged
    {
        public const string NAME_COMPARER = "Name";
        public const string COUNT_COMPARER = "Count";
        public const string RARITY_COMPARER = "Rarity";

        private readonly List<EntryData> entryDatas;
        private readonly List<Equipment> equipments;

        private readonly object stateLock = new object();

        private readonly IReadOnlyDictionary<string, Comparer> comparers;

        public StateCargo(List<EntryData> entryDatas, List<Equipment> equipments, ILanguage languages, string comparer)
        {
            comparers = new Dictionary<string, Comparer>
            {
                [NAME_COMPARER] = (a, b) => string.Compare(languages.Translate(a.Key), languages.Translate(b.Key), StringComparison.InvariantCultureIgnoreCase),
                [COUNT_COMPARER] = (a, b) => b.Value.Count.CompareTo(a.Value.Count),
                [RARITY_COMPARER] = (a, b) => ((int) a.Value.Data.Rarity).CompareTo((int) b.Value.Data.Rarity)
            };

            Ingredients = new SortedObservableCounter(comparers[comparer]);
            languages.PropertyChanged += (o, e) => Ingredients.RefreshSort();
            
            this.entryDatas = entryDatas;
            this.equipments = equipments;
            LoadBaseData();
        }

        public void ChangeComparer(string newComparer, Func<Entry, Entry, int> priorityComparison = null)
        {
            Comparer comparer;
            if (priorityComparison != null)
            {
                comparer = (a, b) =>
                           {
                               var priority = priorityComparison(a.Value, b.Value);
                               if (priority == 0)
                               {
                                   return comparers[newComparer](a, b);
                               }

                               return priority;
                           };
            }
            else
            {
                comparer = comparers[newComparer];
            }

            Ingredients.RefreshSort(comparer);
        }

        public SortedObservableCounter Ingredients { get; }

        public void LoadBaseData()
        {
            lock (stateLock)
            {
                var toAdd = entryDatas.Where(e => !Ingredients.ContainsKey(e.Name));
                foreach (var item in toAdd)
                {
                    Ingredients.Add(new KeyValuePair<string, Entry>(item.Name, new Entry(item)));
                }
            }
        }

        // Batching: while a batch is open, sorting is deferred and done once when the outermost batch closes.
        // Previously every single IncrementCargo outside of the initial load re-sorted the whole list, so a
        // ShipLocker/Materials dump of ~200 items triggered ~200 sorts on the UI thread.
        private int batchDepth;
        private bool sortPending;

        public void InitLoad()
        {
            batchDepth++;
        }

        public void CompleteLoad()
        {
            if (batchDepth > 0)
            {
                batchDepth--;
            }

            if (batchDepth == 0 && sortPending)
            {
                sortPending = false;
                Ingredients.SortInPlace();
            }
        }

        public void IncrementCargo(string name, int change)
        {
            if (name == null)
            {
                return;
            }

            lock (stateLock)
            {
                if (!Ingredients.ContainsKey(name))
                {
                    // a material discovered at runtime (see ItemNameConverter.Register) has its EntryData
                    // in the shared list: use it so it gets its proper kind/tab instead of "Unknown"
                    var data = FindEntryData(name) ?? new EntryData
                    {
                        FormattedName = name,
                        Kind = Kind.Unknown,
                        Name = name,
                        Unused = true
                    };
                    Ingredients[name] = new Entry(data);
                }
                Ingredients.Increment(name, change);
            }

            if (change != 0)
            {
                if (batchDepth > 0)
                {
                    sortPending = true;
                }
                else
                {
                    Ingredients.SortInPlace();
                }
            }

            OnPropertyChanged(name);
        }

        private EntryData FindEntryData(string name)
        {
            for (var i = entryDatas.Count - 1; i >= 0; i--)
            {
                if (entryDatas[i].Name == name)
                {
                    return entryDatas[i];
                }
            }

            return null;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}