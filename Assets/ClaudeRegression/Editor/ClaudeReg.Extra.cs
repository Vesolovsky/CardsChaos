using System;

namespace ClaudeRegression
{
    public static partial class ClaudeReg
    {
        /// <summary>The plans beyond the PR checks: sweep (cards), skills (level 2 shop and skills), ui (languages).</summary>
        private static Plan BuildExtraPlan(string name)
        {
            switch ((name ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "sweep":
                    return new Plan { Name = "sweep" }
                        .Add("new game: every card of level 1 and level 2 present, reachable and pickable", SweepSession);

                case "skills":
                    return new Plan { Name = "skills" }
                        .Add("level 2: shop, task rewards, every skill, kept through the menu", SkillsSession1)
                        .Add("fresh start: purchases and rewards kept", SkillsSession2);

                case "ui":
                    return new Plan { Name = "ui" }
                        .Add("menu and level 2 screens in every language and resolution", UiSession);
            }

            return null;
        }
    }
}
