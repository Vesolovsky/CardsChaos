using System;
using Vesolovsky.Core.Services.Wallet;
using Vesolovsky.Game.Services.Progress;
using Zenject;

namespace Vesolovsky.Game.Services.Upgrades
{
    /// <summary>
    /// Pays skill points into the wallet as the collection comes together: one for every album
    /// page completed, and a bonus on top for finishing a whole set.
    ///
    /// The card that finishes a set is also the card that finishes that set's last page, so it
    /// pays both at once - one point for the page and the set bonus behind it. That is deliberate:
    /// the last card of a set is the hardest one to find, and it should feel like it.
    ///
    /// It leans entirely on <see cref="ICollectionProgress"/> for the "once only" rule. That
    /// service raises both events exactly once per page and per set ever - a page is recorded
    /// permanently the first time it is correct, and neither event can fire again for something
    /// already on that list - so there is nothing to de-duplicate here. A set emptied and refilled
    /// is a single event and a single payout.
    ///
    /// It also announces what it pays, so the album can say so on screen. See
    /// <see cref="ISkillPointAwards"/> for why that is one announcement rather than one per payout.
    /// </summary>
    public class SkillPointRewarder : ISkillPointAwards, IInitializable, ITickable, IDisposable
    {
        private const int PointsPerPage = 1;
        private const int PointsPerSet = 2;

        private readonly ICollectionProgress _progress;
        private readonly IWalletService _wallet;

        // Paid this frame and not yet announced. See Tick.
        private int _pending;

        public event Action<int> Awarded;

        [Inject]
        public SkillPointRewarder(ICollectionProgress progress, IWalletService wallet)
        {
            _progress = progress;
            _wallet = wallet;
        }

        public void Initialize()
        {
            _progress.PageCompleted += OnPageCompleted;
            _progress.SetCompleted += OnSetCompleted;
        }

        public void Dispose()
        {
            _progress.PageCompleted -= OnPageCompleted;
            _progress.SetCompleted -= OnSetCompleted;
        }

        /// <summary>
        /// Announces whatever was paid, once, on the frame after it was paid.
        ///
        /// The wait is the whole point. A single filed card can raise several payouts inside one
        /// call - the page it completed, and the set bonus behind it - and announcing each as it
        /// lands would put two notices on screen for one thing the player did. Held to the end of
        /// the frame they are one number.
        /// </summary>
        public void Tick()
        {
            if (_pending == 0)
                return;

            int points = _pending;
            _pending = 0;

            Awarded?.Invoke(points);
        }

        private void OnPageCompleted(string setId, int pageIndex)
        {
            Pay(PointsPerPage);
        }

        private void OnSetCompleted(string setId)
        {
            Pay(PointsPerSet);
        }

        private void Pay(int points)
        {
            _wallet.AddRealCurrency(CurrencyType.SkillPoints, points);
            _pending += points;
        }
    }
}
