using System;

namespace ClaudeRegression
{
    public static partial class ClaudeReg
    {
        /// <summary>The plans beyond the PR checks: sweep (cards), skills (level 2 shop and skills), ui (languages), pad (gamepad and Steam Deck), inspect (close-up light), place2 (spots for cards above eye height), sweep2 (level 2 cards only), settingsfit (menu settings in every language), mira / mira1 (Mira's help on level 2 / level 1 in every language), achlevels ('everything' achievements need both levels), totals (both levels added up on the save slot and the level 2 ending, every language).</summary>
        private static Plan BuildExtraPlan(string name)
        {
            switch ((name ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "achlevels":
                    return new Plan { Name = "achlevels" }
                        .Add("new game: 'everything' achievements need both levels", AchLevelsSession1, after: AchLevelsBetween)
                        .Add("fresh start on that save without its notes (an older save): catches up level by level", AchLevelsSession2);

                case "sweep":
                    return new Plan { Name = "sweep" }
                        .Add("new game: every card of level 1 and level 2 present, reachable and pickable", SweepSession);

                case "skills":
                    return new Plan { Name = "skills" }
                        .Add("level 2: shop, task rewards, every skill, kept through the menu", SkillsSession1)
                        .Add("fresh start: purchases and rewards kept", SkillsSession2);

                case "skills1":
                    return new Plan { Name = "skills1" }
                        .Add("level 1 (new game): shop, task rewards, every skill, kept through the menu", Skills1Session1)
                        .Add("fresh start: purchases and rewards kept", SkillsSession2);

                case "ui":
                    return new Plan { Name = "ui" }
                        .Add("menu and level 2 screens in every language and resolution", UiSession);

                case "pad":
                    return new Plan { Name = "pad" }
                        .Add("new game on level 1 played with a pad, the mouse and keyboard alongside, then as on a Steam Deck", PadSession);

                case "place2":
                    return new Plan { Name = "place2" }
                        .Add("level 2: new spots for the cards above eye height", PlaceSession);

                case "sweep2":
                    return new Plan { Name = "sweep2" }
                        .Add("new game: every card of level 2 present, reachable and pickable", Sweep2Session);

                case "inspect":
                    return new Plan { Name = "inspect" }
                        .Add("close-up light after Continue and the portal both ways", InspectSession)
                        .Add("fresh start: close-up light after Continue, levels compared", InspectSession2);

                case "settingsfit":
                    return new Plan { Name = "settingsfit" }
                        .Add("menu settings in every language at 1280x800 and 1920x1080, and the key row naming both skills", SettingsFitSession);

                case "mira":
                    return new Plan { Name = "mira" }
                        .Add("level 2: Mira's help on the rug and on the coffee table, both popups in every language, every gathered card in reach", MiraSession);

                case "totals":
                    return new Plan { Name = "totals" }
                        .Add("level 2 fixture: save slot and end-of-game stats add both levels up, every language", TotalsSession);

                case "mira1":
                    return new Plan { Name = "mira1" }
                        .Add("level 1 (new game): Mira's help with ten cards missing, both popups in every language", Mira1Session);
            }

            return BuildOldSavePlan(name);
        }
    }
}
