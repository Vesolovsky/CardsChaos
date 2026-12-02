using System;

namespace Vesolovsky.Game.Services.Upgrades
{
    /// <summary>
    /// Skill points as news: raised the moment some are earned, for whatever wants to say so on
    /// screen. The wallet remains the truth about what the player has - nothing should keep a
    /// balance from these.
    ///
    /// One announcement per moment of earning rather than one per payout. The card that finishes a
    /// set also finishes that set's last page and so pays twice, but the player did one thing and
    /// should be told once; <see cref="SkillPointRewarder"/> adds those payouts up and announces
    /// the total.
    /// </summary>
    public interface ISkillPointAwards
    {
        /// <summary>Raised with the points earned, once per moment of earning.</summary>
        event Action<int> Awarded;
    }
}
