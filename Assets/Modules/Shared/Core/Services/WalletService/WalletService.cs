using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Core.UISystem.Init;
using UniRx;
using UnityEngine;
using Zenject;

namespace Vesolovsky.Core.Services.Wallet
{
    public class WalletService : IWalletService, IAsyncInitializable, IDisposable
    {
        public event Action<CurrencyType, long> RealCurrencyChanged;

        private readonly Dictionary<CurrencyType, IReactiveProperty<long>> _displayedCurrencies;
        private readonly IWallet _wallet;
        private readonly ISaveLifecycle _saveLifecycle;

        /// <param name="saveLifecycle">
        /// Optional so a wallet that is not backed by a save (or a game without one) still binds.
        /// When it is there, the displayed balances are re-read whenever the save behind the wallet
        /// stops being the game it was.
        /// </param>
        [Inject]
        public WalletService(IWallet wallet, [InjectOptional] ISaveLifecycle saveLifecycle = null)
        {
            _wallet = wallet;
            _displayedCurrencies = new Dictionary<CurrencyType, IReactiveProperty<long>>();
            _saveLifecycle = saveLifecycle;

            if (_saveLifecycle == null)
                return;

            _saveLifecycle.Cleared += ReseedDisplayedCurrencies;
            _saveLifecycle.SlotChanged += ReseedDisplayedCurrencies;

            // "Don't save" on the way out with auto-save off puts the copy on disk back in place;
            // the points earned since the last write are gone from the save and must go from the
            // display too, or the next game shows them and every later delta lands on top.
            _saveLifecycle.Reloaded += ReseedDisplayedCurrencies;
        }

        public void Dispose()
        {
            if (_saveLifecycle == null)
                return;

            _saveLifecycle.Cleared -= ReseedDisplayedCurrencies;
            _saveLifecycle.SlotChanged -= ReseedDisplayedCurrencies;
            _saveLifecycle.Reloaded -= ReseedDisplayedCurrencies;
        }

        /// <summary>
        /// Returns a completed task: the wallet reads from already loaded save data.
        /// The signature stays async to satisfy <see cref="IAsyncInitializable"/>.
        /// </summary>
        public UniTask Initialize()
        {
            var currencyTypes = _wallet.FetchAllCurrencyTypes();

            foreach (var type in currencyTypes)
            {
                var balance = _wallet.FetchBalance(type);
                _displayedCurrencies[type] = new ReactiveProperty<long>(balance);
            }

            return UniTask.CompletedTask;
        }

        /// <summary>
        /// Takes the displayed balances from the wallet again, after a new game, a change of save
        /// slot or the save being read back from disk.
        ///
        /// The displayed balances are a copy, taken once at boot, that the real ones are then kept
        /// in step with by delta - <see cref="AddRealCurrency"/> adds the same amount to both. That
        /// only holds while both started from the same save. Once the save behind the wallet is
        /// wiped or replaced, every later delta would be added to the old game's figure. The same
        /// reactive properties are updated rather than replaced, so anything already bound to them
        /// follows along; a currency the new save does not have reads zero.
        /// </summary>
        private void ReseedDisplayedCurrencies()
        {
            try
            {
                var present = new HashSet<CurrencyType>();

                foreach (CurrencyType type in _wallet.FetchAllCurrencyTypes())
                {
                    present.Add(type);
                    long balance = _wallet.FetchBalance(type);

                    if (_displayedCurrencies.TryGetValue(type, out IReactiveProperty<long> displayed))
                        displayed.Value = balance;
                    else
                        _displayedCurrencies[type] = new ReactiveProperty<long>(balance);
                }

                foreach (KeyValuePair<CurrencyType, IReactiveProperty<long>> pair in _displayedCurrencies)
                {
                    if (!present.Contains(pair.Key))
                        pair.Value.Value = 0;
                }
            }
            catch (Exception e)
            {
                // Raised from the middle of a new game or a slot change. A wallet that cannot read
                // the new save must not take that change down with it; it will show a stale figure
                // until the next sync instead.
                Debug.LogException(e);
            }
        }

        public IReadOnlyReactiveProperty<long> GetDisplayCurrency(CurrencyType type)
        {
            if (!_displayedCurrencies.ContainsKey(type))
            {
                Debug.LogError($"Currency type: '{type}' does not exist in displayed currencies.");
                return null;
            }

            return _displayedCurrencies[type];
        }

        public long GetRealCurrencyBalance(CurrencyType type)
        {
            var balance = _wallet.FetchBalance(type);

            if (balance == -1)
            {
                Debug.LogError($"Failed to fetch balance for currency type: '{type}'.");
            }

            return balance;
        }

        public void AddDisplayedCurrency(CurrencyType type, long delta)
        {
            if (!_displayedCurrencies.ContainsKey(type))
            {
                Debug.LogError($"Cannot add to displayed currency. Currency type: '{type}' does not exist.");
                return;
            }

            var newValue = _displayedCurrencies[type].Value + delta;
            var clampedNewValue = newValue < 0 ? 0 : newValue;

            _displayedCurrencies[type].Value = clampedNewValue;
        }

        public void SetDisplayedCurrency(CurrencyType type, long value)
        {
            if (!_displayedCurrencies.ContainsKey(type))
            {
                Debug.LogError($"Cannot set displayed currency. Currency type: '{type}' does not exist.");
                return;
            }

            _displayedCurrencies[type].Value = value;
        }

        public void AddRealCurrency(CurrencyType type, long delta, bool syncDisplayed = true)
        {
            var newBalance = _wallet.AddDelta(type, delta);

            if (syncDisplayed)
            {
                AddDisplayedCurrency(type, delta);
            }
            RealCurrencyChanged?.Invoke(type, newBalance);
        }

        public void SetRealCurrency(CurrencyType type, long value, bool syncDisplayed = true)
        {
            _wallet.SetBalance(type, value);

            if (syncDisplayed)
            {
                SetDisplayedCurrency(type, value);
            }
            RealCurrencyChanged?.Invoke(type, value);
        }

        public void SyncDisplayedCurrency(CurrencyType type)
        {
            if (!_displayedCurrencies.ContainsKey(type))
            {
                Debug.LogError($"Cannot sync displayed currency. Currency type: '{type}' does not exist.");
                return;
            }

            var realBalance = _wallet.FetchBalance(type);

            if (realBalance == -1)
            {
                Debug.LogError($"Failed to sync displayed currency. Could not fetch real balance for currency type: '{type}'.");
                return;
            }

            _displayedCurrencies[type].Value = realBalance;
        }
    }
}
