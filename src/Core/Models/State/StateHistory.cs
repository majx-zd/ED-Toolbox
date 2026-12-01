using EDEngineer.Models.Utils;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace EDEngineer.Models.State
{
    public class StateHistory : INotifyPropertyChanged
    {
        private string _system;
        private string _settlement;
        public StateHistory()
        {
            System = "Sol";
        }


        public string System { 
            get => _system; 
            set {
                if (_system == value)
                {
                    return; // FSDJump/Location fire constantly, avoid useless UI notifications
                }

                Settlement = string.Empty;
                _system = value;
                OnPropertyChanged();
            }
        }

        private double[] _starPos;

        /// <summary>Coordinates of the current system (journal StarPos), used for distances in the Locations tab.</summary>
        public double[] StarPos
        {
            get => _starPos;
            set
            {
                _starPos = value;
                OnPropertyChanged();
            }
        }

        private int? _mercCoins;

        /// <summary>
        /// Merc Coin balance (Operations update, 4.4). Elite only reports it in the Statistics event
        /// (Bank_Account.MercCoins_Current), which is written once after each LoadGame.
        /// </summary>
        public int? MercCoins
        {
            get => _mercCoins;
            set
            {
                if (_mercCoins == value)
                {
                    return;
                }

                _mercCoins = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(MercCoinsDisplay));
            }
        }

        public string MercCoinsDisplay => _mercCoins.HasValue ? $"   |   Merc Coin: {_mercCoins.Value:N0}" : string.Empty;
        public string Settlement
        {
            get => _settlement;
            set
            {
                if (_settlement == value)
                {
                    return;
                }

                _settlement = value;
                OnPropertyChanged();
            }
        }

        public void IncrementCargo(string name, int change, bool reward)
        {
            if (change <= 0 || name == null)
            {
                return;
            }

            if (!Loots.ContainsKey(name))
            {
                Loots[name] = new Dictionary<string, int>();
            }

            string location = System;
            if (reward)
            {
                location = "Mission reward";
            }
            else
            {
                if (!string.IsNullOrEmpty(Settlement))
                {
                    location = $"{Settlement} ({System})";
                }
            }
            
            if (!Loots[name].ContainsKey(location))
            {
                Loots[name][location] = change;
            }
            else
            {
                Loots[name][location] += change;
            }
            OnPropertyChanged();
        }

        public Dictionary<string, Dictionary<string, int>> Loots { get; } = new Dictionary<string, Dictionary<string, int>>();

        public event PropertyChangedEventHandler PropertyChanged;
        [NotifyPropertyChangedInvocator]
        protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}