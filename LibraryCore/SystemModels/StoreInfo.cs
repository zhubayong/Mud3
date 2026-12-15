using MirDB;
using System;
using System.Collections.Generic;

namespace Library.SystemModels
{
    public sealed class StoreInfo : DBObject
    {
        [IsIdentity]
        public ItemInfo Item
        {
            get { return _Item; }
            set
            {
                if (_Item == value) return;

                var oldValue = _Item;
                _Item = value;

                OnChanged(oldValue, value, "Item");
            }
        }
        private ItemInfo _Item;

        public int Price
        {
            get { return _Price; }
            set
            {
                if (_Price == value) return;

                var oldValue = _Price;
                _Price = value;

                OnChanged(oldValue, value, "Price");
            }
        }
        private int _Price;

        public int HuntGoldPrice
        {
            get => _HuntGoldPrice;
            set
            {
                if (_HuntGoldPrice == value) return;

                int oldValue = _HuntGoldPrice;
                _HuntGoldPrice = value;

                OnChanged(oldValue, value, "HuntGoldPrice");
            }
        }
        private int _HuntGoldPrice;

        public string Filter
        {
            get { return _Filter; }
            set
            {
                if (_Filter == value) return;

                var oldValue = _Filter;
                _Filter = value;

                OnChanged(oldValue, value, "Filter");
            }
        }
        private string _Filter;

        public bool Available
        {
            get { return _Available; }
            set
            {
                if (_Available == value) return;

                var oldValue = _Available;
                _Available = value;

                OnChanged(oldValue, value, "Available");
            }
        }
        private bool _Available;

        public int Duration
        {
            get { return _Duration; }
            set
            {
                if (_Duration == value) return;

                var oldValue = _Duration;
                _Duration = value;

                OnChanged(oldValue, value, "Duration");
            }
        }
        private int _Duration;

        public static IEnumerable<string> GetFilterTokens(string filter)
        {
            if (string.IsNullOrWhiteSpace(filter))
                yield break;

            string[] tokens = filter.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < tokens.Length; i++)
            {
                string trimmed = tokens[i].Trim();
                if (!string.IsNullOrWhiteSpace(trimmed))
                    yield return trimmed;
            }
        }

        public static bool HasFilterToken(string filter, string category)
        {
            if (string.IsNullOrWhiteSpace(filter) || string.IsNullOrWhiteSpace(category))
                return false;

            string target = category.Trim();
            foreach (string token in GetFilterTokens(filter))
            {
                if (string.Equals(token, target, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }
    }

}
