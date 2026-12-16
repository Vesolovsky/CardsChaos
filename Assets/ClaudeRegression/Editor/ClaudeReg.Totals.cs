using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TMPro;
using UnityEngine;
using Vesolovsky.Core.Localization;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Letters;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Services.Stats;
using Vesolovsky.Game.Views;
using Vesolovsky.Game.Views.Album;
using Vesolovsky.Game.Views.MainMenu;

namespace ClaudeRegression
{
    /// <summary>
    /// Plan "totals" (Piotr, 12-16): save slots and the end of level 2 show both levels added up.
    /// Runs on Piotr's level 2 fixture (level 1 finished, level 2 under way):
    /// the Load Game slot in every language with the real totals; F3 and the finale; the menu's
    /// album memento and the Load Game slot (now with its Completed badge) in every language;
    /// then the same two screens with the largest believable numbers put into the save in memory.
    /// Every screen is shot at 1920x1080 and 1280x800 (the shots measure every label: FIT lines),
    /// and the font size each line ended up at is logged as SIZE.
    /// </summary>
    public static partial class ClaudeReg
    {
        private static readonly string[] SlotLineFields = { "titleLabel", "modeLabel", "lastPlayedLabel", "progressLabel", "playtimeLabel", "completedLabel" };

        private static readonly string[] FinaleLineFields =
        {
            "collectedCardsText", "cardsPickedUpText", "thrownCardsText", "skillsUsedText", "timePlayedText",
            "sessionsPlayedText", "distanceTraveledText", "peakCorrectlyPlacedText", "completionDateText",
        };

        private static IEnumerator TotalsSession()
        {
            yield return BootStep("1");
            yield return Guarded(TotalsSlotsBefore, "2", "Load Game slot: both levels added up, every language");
            yield return Guarded(TotalsIntoLevel2, "3", "Into level 2");
            yield return Guarded(Pr29FileLastRegularCard, "4", "F3, then file the last ordinary card by hand");
            yield return Guarded(TotalsFinale, "5", "File the final card: finale shows both levels, to Credits");
            yield return Guarded(TotalsAfterEnding, "6", "Menu album memento and Load Game slot after the ending, every language");
            yield return Guarded(TotalsWorstCase, "7", "The largest believable totals, every language");
        }

        // -----------------------------------------------------------------------------------------
        // What the screens should say, worked out here on its own rather than through the game's sum
        // -----------------------------------------------------------------------------------------

        private sealed class Totals
        {
            public int Collected, Total;
            public long PickedUp, Thrown, Skills, Sessions;
            public double Playtime, Distance;
            public int Streak;
            public string Levels = string.Empty;
        }

        private static Totals ExpectedTotals(GameSave save, PlayerStatsData currentOverride)
        {
            var t = new Totals();
            if (save == null)
                return t;

            int current = GameLevels.Of(save);
            var parts = new List<KeyValuePair<int, PlayerStatsData>> { new KeyValuePair<int, PlayerStatsData>(current, currentOverride ?? save.PlayerStats) };
            if (save.Levels != null)
                parts.AddRange(save.Levels.Where(l => l.Key != current && l.Value != null).Select(l => new KeyValuePair<int, PlayerStatsData>(l.Key, l.Value.PlayerStats)));

            foreach (KeyValuePair<int, PlayerStatsData> part in parts.OrderBy(p => p.Key))
            {
                PlayerStatsData s = part.Value;
                if (s == null)
                    continue;

                int total = Math.Max(0, s.TotalCards);
                int collected = Math.Min(Math.Max(0, s.CorrectlyPlacedCards), total);
                t.Total += total;
                t.Collected += collected;
                t.PickedUp += s.CardsPickedUp;
                t.Thrown += s.CardsThrown;
                t.Skills += s.SkillsUsed;
                t.Sessions += s.SessionsPlayed;
                t.Playtime += s.PlaytimeSeconds;
                t.Distance += s.DistanceTraveled;
                t.Streak = Math.Max(t.Streak, s.PeakCorrectPlacementStreak);
                t.Levels += $"[L{part.Key}: {collected}/{total}, {s.PlaytimeSeconds:0} s, picked {s.CardsPickedUp}, thrown {s.CardsThrown}, skills {s.SkillsUsed}, sessions {s.SessionsPlayed}, {s.DistanceTraveled:0} m, streak {s.PeakCorrectPlacementStreak}] ";
            }

            return t;
        }

        private static string DistanceText(double units)
        {
            int total = Mathf.Max(0, (int)units);
            return $"{total / 1000}km {total % 1000}m";
        }

        private static TMP_Text LabelOf(object owner, string field)
        {
            Component c = GetOr<Component>(owner, field, null);
            return c == null ? null : c.GetComponent<TMP_Text>();
        }

        private static string SizesOf(object owner, IEnumerable<string> fields)
        {
            return string.Join(", ", fields.Select(f =>
            {
                TMP_Text t = LabelOf(owner, f);
                if (t == null || !t.gameObject.activeInHierarchy)
                    return null;
                t.ForceMeshUpdate();
                return $"{f.Replace("Label", "").Replace("Text", "")} {t.fontSize:0.#}{(t.enableAutoSizing ? $" [{t.fontSizeMin:0}-{t.fontSizeMax:0}]" : "")} {t.textInfo?.lineCount ?? 0} line(s)";
            }).Where(s => s != null));
        }

        // -----------------------------------------------------------------------------------------
        // The Load Game popup
        // -----------------------------------------------------------------------------------------

        /// <summary>Opens Load Game, checks the active slot against the expected totals, shoots it, closes it.</summary>
        private static IEnumerator LoadSlotTotals(string code, string shot, Totals expected, bool expectBadge, Vector2Int[] sizes)
        {
            yield return ClickMenuCard(MainMenuAction.LoadGame, () => SlotsView() != null);
            yield return Wait(SlotsViewReady, 20, "load popup ready");
            SaveSlotsView view = SlotsView();
            if (!Check(_lastWaitOk && view != null, $"[{code}] Load Game shown"))
                yield break;

            yield return Sleep(0.4f);
            SaveSlotCard[] cards = (SaveSlotCard[])Get(view, "slotCards");
            SaveSlotCard card = cards?.FirstOrDefault(c => c != null && c.HasSummary && c.Summary.IsActive);
            if (Check(card != null && card.IsOccupied, $"[{code}] The active slot holds the game"))
            {
                SaveSlotSummary s = card.Summary;
                Check(s.TotalCards == expected.Total && s.CardsCollected == expected.Collected,
                    $"[{code}] Slot cards = both levels: {s.CardsCollected}/{s.TotalCards} (expected {expected.Collected}/{expected.Total})");
                Check(Math.Abs(s.PlaytimeSeconds - expected.Playtime) < 1.0,
                    $"[{code}] Slot playtime = both levels: {s.PlaytimeSeconds:0} s (expected {expected.Playtime:0} s)");

                string progress = string.Format(CultureInfo.InvariantCulture, LocalizedText.Get("Cards collected {0}/{1}"), expected.Collected, expected.Total);
                string playtime = LocalizedText.Format("Time played: {0}", StatsFormat.Playtime(expected.Playtime));
                TMP_Text progressLabel = LabelOf(card, "progressLabel");
                TMP_Text playtimeLabel = LabelOf(card, "playtimeLabel");
                Check(progressLabel != null && progressLabel.text == progress, $"[{code}] Progress line '{progressLabel?.text}' == '{progress}'");
                Check(playtimeLabel != null && playtimeLabel.text == playtime, $"[{code}] Playtime line '{playtimeLabel?.text}' == '{playtime}'");

                GameObject badge = GetOr<GameObject>(card, "completedBadge", null);
                Check(badge != null && badge.activeInHierarchy == expectBadge, $"[{code}] Completed badge shown {badge != null && badge.activeInHierarchy} (expected {expectBadge})");

                foreach (string field in SlotLineFields)
                {
                    TMP_Text t = LabelOf(card, field);
                    if (t == null || !t.gameObject.activeInHierarchy)
                        continue;
                    t.ForceMeshUpdate();
                    if (t.enableAutoSizing)
                        Check(t.fontSize >= t.fontSizeMin - 0.01f && !t.isTextTruncated,
                            $"[{code}] Slot {field} '{t.text}' fits at {t.fontSize:0.#} (auto {t.fontSizeMin:0}-{t.fontSizeMax:0}), not cut");
                }

                Note("SIZE", $"[{code}] {shot} slot {card.Slot}: {SizesOf(card, SlotLineFields)}");
            }

            CheckNoRawText(view.gameObject, $"Load Game [{code}]");
            yield return Shot($"{shot}_{code}", sizes);
            yield return CloseSlots(view);
        }

        // -----------------------------------------------------------------------------------------
        // The closing spread
        // -----------------------------------------------------------------------------------------

        private static void CheckFinaleLines(AlbumFinalCardLayout layout, string code, Totals t, string where)
        {
            EndgameSummary ending = CurrentSave?.Endgame;
            DateTime completedAt = ending?.CompletedAt ?? DateTime.Now;
            var expected = new Dictionary<string, string>
            {
                ["collectedCardsText"] = LocalizedText.Format("Collected cards: {0}/{1}", t.Collected, t.Total),
                ["cardsPickedUpText"] = LocalizedText.Format("Cards picked up: {0}", t.PickedUp),
                ["thrownCardsText"] = LocalizedText.Format("Cards thrown: {0}", t.Thrown),
                ["skillsUsedText"] = LocalizedText.Format("Skills used: {0}", t.Skills),
                ["timePlayedText"] = LocalizedText.Format("Playtime: {0}", StatsFormat.Playtime(t.Playtime)),
                ["sessionsPlayedText"] = LocalizedText.Format("Sessions played: {0}", t.Sessions),
                ["distanceTraveledText"] = LocalizedText.Format("Distance traveled: {0}", DistanceText(t.Distance)),
                ["peakCorrectlyPlacedText"] = LocalizedText.Format("Longest correctly placed streak: {0}", t.Streak),
                ["completionDateText"] = LocalizedText.Format("Completion date: {0}", completedAt.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)),
            };

            var wrong = new List<string>();
            var sizes = new List<float>();
            foreach (string field in FinaleLineFields)
            {
                TMP_Text text = LabelOf(layout, field);
                if (text == null)
                {
                    wrong.Add($"{field} missing");
                    continue;
                }

                text.ForceMeshUpdate();
                sizes.Add(text.fontSize);
                if (text.text != expected[field])
                    wrong.Add($"{field} '{text.text}' != '{expected[field]}'");
                if (text.isTextTruncated || (text.isTextOverflowing && text.overflowMode != TextOverflowModes.Overflow))
                    wrong.Add($"{field} cut at {text.fontSize:0.#}");
            }

            Check(wrong.Count == 0, $"[{code}] {where}: every line shows both levels and fits{(wrong.Count == 0 ? "" : ": " + string.Join(" | ", wrong))}");
            Note("SIZE", $"[{code}] {where}: {SizesOf(layout, FinaleLineFields)}");
            if (sizes.Count > 0)
            {
                float min = sizes.Min(), max = sizes.Max();
                Observe(min >= max * 0.75f, $"[{code}] {where}: line sizes {min:0.#}..{max:0.#} (smallest at least 75% of the largest)");
            }
        }

        /// <summary>Opens the menu album on its finished spread, checks the lines, shoots it, closes it.</summary>
        private static IEnumerator MementoTotals(string code, string shot, Totals t, Vector2Int[] sizes)
        {
            yield return ClickMenuCard(MainMenuAction.Album, () => FindAll<CardAlbumView>().Any(v => v.IsShown));
            CardAlbumView album = null;
            yield return Wait(() => (album = FindAll<CardAlbumView>().FirstOrDefault(v => v.IsShown)) != null && GetOr(album, "_isSetUp", false), 20, "menu album shown");
            if (!Check(album != null, $"[{code}] Menu album opened"))
                yield break;

            yield return Sleep(1.2f);
            var layout = (AlbumFinalCardLayout)Get(album, "finalLayout");
            if (Check(layout != null && layout.gameObject.activeInHierarchy, $"[{code}] The menu album opens on the finished closing spread"))
                CheckFinaleLines(layout, code, t, "memento");

            CheckNoRawText(album.gameObject, $"menu album memento [{code}]");
            yield return Shot($"{shot}_{code}", sizes);

            Click(GetOr<VButton>(album, "closeButton", null));
            yield return Wait(() => album == null || !album.IsShown, 10, "menu album closed");
            yield return Wait(MenuReady, 20, "menu ready", quiet: true);
            yield return Sleep(0.3f);
        }

        // -----------------------------------------------------------------------------------------
        // Steps
        // -----------------------------------------------------------------------------------------

        private static List<string> TotalsLocales()
        {
            List<string> codes = LocalesArg(AllLocales).ToList();
            if (codes.Remove("pl"))
                codes.Insert(0, "pl");
            return codes;
        }

        private static IEnumerator TotalsSlotsBefore()
        {
            BeginStep("2", "Load Game slot: both levels added up, every language");
            GameSave save = CurrentSave;
            Check(GameLevels.Of(save) == GameLevels.Second && save.Levels != null && save.Levels.ContainsKey(GameLevels.First),
                $"Fixture: on level 2 with level 1 stashed (level {GameLevels.Of(save)}, stashed {(save.Levels == null ? "none" : string.Join(",", save.Levels.Keys))})");
            Totals t = ExpectedTotals(save, null);
            Note("INFO", $"Expected slot totals {t.Collected}/{t.Total}, {t.Playtime:0} s: {t.Levels}");
            Check(t.Total > Math.Max(0, save.PlayerStats?.TotalCards ?? 0), "The totals are more than level 2 alone");

            foreach (string code in TotalsLocales())
            {
                yield return SetLanguage(code);
                yield return Wait(MenuReady, 20, "menu ready", quiet: true);
                yield return LoadSlotTotals(code, "load_before", t, expectBadge: false, ShotSizes());
            }

            EndStep();
        }

        private static IEnumerator TotalsIntoLevel2()
        {
            BeginStep("3", "Into level 2");
            yield return SetLanguage("pl");
            SetAutoSave(true);
            yield return ContinueFromMenu("Continue");
            if (!_fatal)
                Check(RoomLevel == GameLevels.Second, $"In level 2 (room level {RoomLevel})");
            EndStep();
        }

        private static IEnumerator TotalsFinale()
        {
            BeginStep("5", "File the final card: finale shows both levels, to Credits");
            EpilogueCard epilogue = null;
            yield return Wait(() => (epilogue = FinalCardInRoom()) != null && epilogue.IsReleased, 15, "final card released");
            if (!Check(epilogue != null && epilogue.IsReleased, "The final card was released"))
            {
                Fatal("final card never released");
                EndStep();
                yield break;
            }

            yield return Sleep(2.5f);

            yield return PickUpAndFileFinalCard(expectCredits: true);

            EndgameSummary ending = CurrentSave?.Endgame;
            if (Check(ending != null, "The level 2 ending is recorded"))
            {
                var all = GetOr<PlayerStatsData>(ending, "AllLevelsStats", null);
                Totals t = ExpectedTotals(CurrentSave, ending.Stats);
                Note("INFO", $"Ending: level 2 {ending.Stats?.CorrectlyPlacedCards}/{ending.Stats?.TotalCards}; expected totals {t.Collected}/{t.Total}, {t.Playtime:0} s: {t.Levels}");
                if (Check(all != null, "The ending keeps both levels' totals (Endgame.AllLevelsStats)"))
                {
                    Check(all.TotalCards == t.Total && all.CorrectlyPlacedCards == t.Collected && all.CorrectlyPlacedCards == all.TotalCards,
                        $"Frozen totals cards {all.CorrectlyPlacedCards}/{all.TotalCards} (expected {t.Collected}/{t.Total}, all filed)");
                    Check(Math.Abs(all.PlaytimeSeconds - t.Playtime) < 1.0 && all.CardsPickedUp == t.PickedUp && all.CardsThrown == t.Thrown
                          && all.SkillsUsed == t.Skills && all.SessionsPlayed == t.Sessions && Math.Abs(all.DistanceTraveled - t.Distance) < 0.5
                          && all.PeakCorrectPlacementStreak == t.Streak,
                        $"Frozen totals: {all.PlaytimeSeconds:0} s, picked {all.CardsPickedUp}, thrown {all.CardsThrown}, skills {all.SkillsUsed}, sessions {all.SessionsPlayed}, {all.DistanceTraveled:0} m, streak {all.PeakCorrectPlacementStreak}");
                }

                SetBag("totals.collected", t.Collected);
            }

            EndStep();
        }

        private static IEnumerator TotalsAfterEnding()
        {
            BeginStep("6", "Menu album memento and Load Game slot after the ending, every language");
            if (SceneLoaded(CreditsSceneName))
                yield return LeaveCreditsWithAKey();

            if (!MenuReady())
            {
                Fatal("no menu after the credits");
                EndStep();
                yield break;
            }

            GameSave save = CurrentSave;
            EndgameSummary ending = save?.Endgame;
            Check(GameLevels.Of(save) == GameLevels.Second && ending != null, "The save is on level 2 with its ending");
            var frozen = ending != null ? GetOr<PlayerStatsData>(ending, "AllLevelsStats", null) : null;
            Totals memento = ExpectedTotals(save, ending?.Stats);
            Totals slot = ExpectedTotals(save, null);
            Note("INFO", $"After the ending: memento {memento.Collected}/{memento.Total} {memento.Playtime:0} s (frozen {frozen?.CorrectlyPlacedCards}/{frozen?.TotalCards} {frozen?.PlaytimeSeconds:0} s); slot {slot.Collected}/{slot.Total} {slot.Playtime:0} s");

            foreach (string code in TotalsLocales())
            {
                yield return SetLanguage(code);
                yield return Wait(MenuReady, 20, "menu ready", quiet: true);
                yield return MementoTotals(code, "memento", memento, ShotSizes());
                yield return LoadSlotTotals(code, "load_after", slot, expectBadge: true, ShotSizes());
            }

            EndStep();
        }

        /// <summary>
        /// The largest numbers a long game could believably reach, put into the save in memory
        /// only (the save folder is a throwaway copy): ~100 hours, 9999 cards, five-digit counts.
        /// </summary>
        private static IEnumerator TotalsWorstCase()
        {
            BeginStep("7", "The largest believable totals, every language");
            GameSave save = CurrentSave;
            EndgameSummary ending = save?.Endgame;
            PlayerStatsData level1 = save?.Levels != null && save.Levels.TryGetValue(GameLevels.First, out LevelProgress l1) ? l1?.PlayerStats : null;
            if (!Check(save?.PlayerStats != null && level1 != null && ending != null, "Level 2 tally, level 1 tally and the ending are there"))
            {
                EndStep();
                yield break;
            }

            void Fill(PlayerStatsData s, int cards, double seconds)
            {
                s.TotalCards = cards;
                s.CorrectlyPlacedCards = cards;
                s.PlaytimeSeconds = seconds;
                s.CardsPickedUp = 49999;
                s.CardsThrown = 49999;
                s.SkillsUsed = 4999;
                s.SessionsPlayed = 499;
                s.DistanceTraveled = 49999.4;
                s.PeakCorrectPlacementStreak = 4999;
            }

            // 5000 + 4999 = 9999 cards; 50 h + 49 h 59 min = 99 h 59 min.
            Fill(level1, 5000, 50 * 3600.0);
            Fill(save.PlayerStats, 4999, 49 * 3600.0 + 59 * 60.0 + 30.0);
            var worst = new PlayerStatsData();
            Fill(worst, 9999, 99 * 3600.0 + 59 * 60.0 + 30.0);
            worst.CardsPickedUp = worst.CardsThrown = 99998;
            worst.SkillsUsed = 9998;
            worst.SessionsPlayed = 998;
            worst.DistanceTraveled = 99998.8;
            worst.PeakCorrectPlacementStreak = 4999;
            bool set = SetMember(ending, "AllLevelsStats", worst);
            Check(set, "Worst-case totals put on the ending");

            var memento = new Totals
            {
                Collected = 9999, Total = 9999, PickedUp = 99998, Thrown = 99998, Skills = 9998, Sessions = 998,
                Playtime = worst.PlaytimeSeconds, Distance = worst.DistanceTraveled, Streak = 4999,
            };
            Totals slot = ExpectedTotals(save, null);
            Note("INFO", $"Worst case: slot {slot.Collected}/{slot.Total} {StatsFormat.Playtime(slot.Playtime)}; memento picked {memento.PickedUp}, {DistanceText(memento.Distance)}");

            foreach (string code in TotalsLocales())
            {
                yield return SetLanguage(code);
                yield return Wait(MenuReady, 20, "menu ready", quiet: true);
                yield return MementoTotals(code, "memento_worst", memento, ShotSizes());
                yield return LoadSlotTotals(code, "load_worst", slot, expectBadge: true, ShotSizes());
            }

            EndStep();
        }

        private static bool SetMember(object target, string member, object value)
        {
            if (target == null)
                return false;

            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            System.Reflection.PropertyInfo p = target.GetType().GetProperty(member, flags);
            if (p != null && p.CanWrite)
            {
                p.SetValue(target, value);
                return true;
            }

            System.Reflection.FieldInfo f = target.GetType().GetField(member, flags);
            if (f == null)
                return false;
            f.SetValue(target, value);
            return true;
        }
    }
}
