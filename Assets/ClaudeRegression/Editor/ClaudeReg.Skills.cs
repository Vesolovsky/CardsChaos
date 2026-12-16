using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CardsChaos.Cards;
using CardsChaos.Cards.Album;
using UnityEngine;
using UnityEngine.UI;
using Vesolovsky.Core.Services;
using Vesolovsky.Core.Services.Wallet;
using Vesolovsky.Core.UISystem.UIComponents;
using Vesolovsky.Game.Services.Hud;
using Vesolovsky.Game.Services.Skills;
using Vesolovsky.Game.Services.Upgrades;
using Vesolovsky.Game.Upgrades;
using Vesolovsky.Game.Views;
using Vesolovsky.Game.Views.Album;
using Vesolovsky.Game.Views.Upgrades;
using Object = UnityEngine.Object;

namespace ClaudeRegression
{
    /// <summary>
    /// The "skills" plan, on level 2 of a copy of the real save: the shop sells what it should and
    /// every level is bought through the screen's own buttons at its listed price, every task's
    /// reward takes effect when claimed, every skill does its job with the right cooldown, and all
    /// of it is still there after the menu and after quitting.
    /// </summary>
    public static partial class ClaudeReg
    {
        /// <summary>The level the skills plan is checking: 2 for "skills", 1 for "skills1" (kept across the restart).</summary>
        private static int SkillsLevel => BagInt("skills.level", 2);

        private static IEnumerator SkillsSession1()
        {
            SetBag("skills.level", 2);
            yield return BootStep("1");
            yield return Guarded(EnterLevel2, "2", "Into level 2");
            yield return Guarded(SkillsShop, "3", "Level 2 shop: what is sold, buying every level through the screen");
            yield return Guarded(SkillsTasks, "4", "Level 2 tasks: every reward takes effect");
            yield return Guarded(SkillsHandFan, "4b", "Hand fan at full capacity");
            yield return Guarded(SkillsInUse, "5", "Every skill in use, with its cooldown");
            yield return Guarded(SkillsAfterMenu, "6", "Menu and Continue: purchases and rewards kept");
        }

        private static IEnumerator SkillsSession2()
        {
            yield return BootStep("7");
            yield return Guarded(SkillsAfterRestart, "8", "After quitting: purchases and rewards kept");
        }

        /// <summary>
        /// "skills1": the same checks on a new game's level 1 - its own catalog since the per-level
        /// progress of PR #18, Move Speed and Extra Card Slot for sale, Muscle Memory's window.
        /// </summary>
        private static IEnumerator Skills1Session1()
        {
            SetBag("skills.level", 1);
            yield return BootStep("1");
            yield return Guarded(() => NewGameStep("2", "skills1.slot"), "2", "New Game in an empty slot (Classic)");
            yield return Guarded(SkillsShop, "3", "Level 1 shop: what is sold, buying every level through the screen");
            yield return Guarded(SkillsTasks, "4", "Level 1 tasks: every reward takes effect");
            yield return Guarded(SkillsHandFan, "4b", "Hand fan at full capacity");
            yield return Guarded(SkillsInUse, "5", "Every skill in use, with its cooldown");
            yield return Guarded(SkillsAfterMenu, "6", "Menu and Continue: purchases and rewards kept");
        }

        // =========================================================================================
        // 3. The shop
        // =========================================================================================

        private static List<LeveledUpgradeDefinition> SoldUpgrades(UpgradeCatalog catalog) =>
            catalog.Permanents.Cast<LeveledUpgradeDefinition>().Concat(catalog.Skills)
                .Where(d => d != null && !d.IsTaskUnlocked && !catalog.IsCarriedOver(d))
                .ToList();

        private static string Levels(LeveledUpgradeDefinition d)
        {
            var parts = new List<string>();
            for (int level = 1; level <= d.MaxLevel; level++)
            {
                string part = $"{d.GetCost(level)}SP:{d.GetValue(level).ToString("0.##", CultureInfo.InvariantCulture)}";
                if (d is SkillDefinition s)
                    part += $"/{s.GetCooldown(level).ToString("0.#", CultureInfo.InvariantCulture)}s";
                parts.Add(part);
            }

            return string.Join(" ", parts);
        }

        private static IEnumerator SkillsShop()
        {
            int L = SkillsLevel;
            BeginStep("3", $"Level {L} shop: what is sold, buying every level through the screen");
            yield return DismissLetters();

            UpgradeCatalog catalog = Resolve<UpgradeCatalog>();
            IUpgradeService upgrades = Resolve<IUpgradeService>();
            IWalletService wallet = Resolve<IWalletService>();
            IGameplayPanels panels = SceneResolve<IGameplayPanels>();
            if (!Check(catalog != null && upgrades != null && wallet != null && panels != null,
                    $"Upgrade services found (catalog {catalog != null}, upgrades {upgrades != null}, wallet {wallet != null}, panels {panels != null})"))
            {
                Fatal("no upgrade services");
                EndStep();
                yield break;
            }

            bool level2Catalog = catalog.name.IndexOf("Level2", StringComparison.OrdinalIgnoreCase) >= 0;
            Observe(L == 2 ? level2Catalog : !level2Catalog, $"Level {L} plays with {(L == 2 ? "its own" : "the level 1")} upgrade catalog ('{catalog.name}')");

            foreach (PermanentUpgradeDefinition p in catalog.Permanents.Where(p => p != null))
                Note("INFO", $"Sold permanent {p.Id} ({p.Kind}) level {upgrades.GetLevel(p)}/{p.MaxLevel}: {Levels(p)}{(p.IsTaskUnlocked ? " task-unlocked" : "")}");
            foreach (SkillDefinition s in catalog.Skills.Where(s => s != null))
                Note("INFO", $"Skill {s.Id} ({s.SkillId}{(s.FiresInstantly ? ", instant" : "")}) level {upgrades.GetLevel(s)}/{s.MaxLevel}: {Levels(s)}" +
                             $"{(s.IsTaskUnlocked ? $" task-unlocked by {s.UnlockedBy?.Id}" : "")} '{s.DisplayName}'");
            foreach (PermanentUpgradeDefinition c in catalog.CarriedOver.Where(c => c != null))
                Note("INFO", $"Carried over {c.Id} ({c.Kind}) at level {upgrades.GetLevel(c)}/{c.MaxLevel} (for sale here: {upgrades.CanLevelUp(c)})");
            foreach (OneTimeUpgradeDefinition t in catalog.OneTimes.Where(t => t != null))
                Note("INFO", $"Task {t.Id} ({t.Kind}, value {t.Value.ToString("0.##", CultureInfo.InvariantCulture)}): " +
                             $"{t.Objective?.Kind} {t.Objective?.Required} [{string.Join(",", t.Objective?.Sets?.Where(x => x != null).Select(x => x.SetId) ?? Enumerable.Empty<string>())}], " +
                             $"available {upgrades.IsAvailable(t)}, claimed {upgrades.IsUnlocked(t)}, claimable {upgrades.CanClaim(t)} '{t.DisplayName}'");

            SkillDefinition sweep = catalog.FindSkill(SkillId.MuscleMemory);
            if (L == 2)
            {
                Check(catalog.Permanents.All(p => p == null || (p.Kind != PermanentUpgradeKind.MoveSpeed && p.Kind != PermanentUpgradeKind.ExtraCardSlot)),
                    "Move Speed and Extra Card Slot are not sold in level 2");
                Check(catalog.CarriedOver.Any(p => p != null && p.Kind == PermanentUpgradeKind.MoveSpeed)
                      && catalog.CarriedOver.Any(p => p != null && p.Kind == PermanentUpgradeKind.ExtraCardSlot),
                    "Move Speed and Extra Card Slot are carried over from level 1");
                Check(sweep != null && sweep.FiresInstantly, $"Clean Sweep is on the Muscle Memory button and fires at once ({sweep?.Id}, instant {sweep?.FiresInstantly})");
            }
            else
            {
                Check(catalog.Permanents.Any(p => p != null && p.Kind == PermanentUpgradeKind.MoveSpeed)
                      && catalog.Permanents.Any(p => p != null && p.Kind == PermanentUpgradeKind.ExtraCardSlot),
                    "Move Speed and Extra Card Slot are sold in level 1");
                Check(!catalog.CarriedOver.Any(p => p != null), "Nothing is carried over into level 1");
                Check(sweep != null && !sweep.FiresInstantly, $"Muscle Memory is on its button and opens a window ({sweep?.Id}, instant {sweep?.FiresInstantly})");
            }

            List<LeveledUpgradeDefinition> sold = SoldUpgrades(catalog);
            int total = sold.Sum(d => Enumerable.Range(1, d.MaxLevel).Sum(l => d.GetCost(l)));
            if (L == 2)
            {
                Observe(total == 210, $"Everything sold in level 2 costs {total} SP in all (Piotr approved 210 in PR #37; 139 before it)");
                // Deep pockets I-V: how many boxed duplicates each asks for (Piotr approved 50/130/220/310/420 in PR #37).
                List<int> pockets = catalog.OneTimes
                    .Where(t => t != null && t.Objective != null && t.Id != null && t.Id.IndexOf("DeepPockets", StringComparison.OrdinalIgnoreCase) >= 0)
                    .Select(t => Convert.ToInt32(t.Objective.Required))
                    .OrderBy(n => n).ToList();
                Observe(pockets.SequenceEqual(new[] { 50, 130, 220, 310, 420 }),
                    $"Deep pockets tasks ask for {string.Join("/", pockets)} boxed duplicates (approved 50/130/220/310/420)");
            }
            else
                Note("INFO", $"Everything sold in level 1 costs {total} SP in all");

            // Clean Sweep is bought to level 1 only here: step 5 tries its level 1 limit first.
            int Target(LeveledUpgradeDefinition d) => d == sweep && L == 2 ? Math.Max(1, upgrades.GetLevel(d)) : d.MaxLevel;
            int need = sold.Sum(d => Enumerable.Range(upgrades.GetLevel(d) + 1, Math.Max(0, Target(d) - upgrades.GetLevel(d))).Sum(l => d.GetCost(l)));
            long balance0 = wallet.GetRealCurrencyBalance(CurrencyType.SkillPoints);
            Note("INFO", $"Balance {balance0} SP; buying the rest here costs {need} SP");

            panels.ToggleUpgrades();
            UpgradesView view = null;
            yield return Wait(() => (view = FindAll<UpgradesView>().FirstOrDefault(v => v.IsShown)) != null, 5, "upgrades screen shown");
            if (!Check(view != null, "The upgrades screen opened"))
            {
                Fatal("no upgrades screen");
                EndStep();
                yield break;
            }

            yield return Sleep(1f);
            CheckNoRawText(view.gameObject, "upgrades screen");
            yield return Shot($"upgrades_level{L}_start");

            List<UpgradeSkillItem> items = view.GetComponentsInChildren<UpgradeSkillItem>(true).ToList();
            UpgradeSkillItem RowOf(LeveledUpgradeDefinition d) => items.FirstOrDefault(i => ReferenceEquals(GetOr<object>(i, "_definition", null), d));

            Check(sold.All(d => RowOf(d) != null), $"Every upgrade for sale has a row ({items.Count} rows for {sold.Count} upgrades)");
            Check(catalog.CarriedOver.All(c => c == null || RowOf(c) == null), "No row for the carried-over upgrades");

            // Short of points: nothing is bought.
            LeveledUpgradeDefinition dear = sold.FirstOrDefault(d => upgrades.GetLevel(d) < d.MaxLevel && d.GetCost(upgrades.GetLevel(d) + 1) > balance0);
            if (dear != null)
            {
                int levelBefore = upgrades.GetLevel(dear);
                Click(GetOr<VButton>(RowOf(dear), "upgradeButton", null));
                yield return Frames(2);
                Check(upgrades.GetLevel(dear) == levelBefore && wallet.GetRealCurrencyBalance(CurrencyType.SkillPoints) == balance0,
                    $"A click on {dear.Id} without the points buys nothing");
            }

            wallet.AddRealCurrency(CurrencyType.SkillPoints, need);
            // A VButton with antiSmasherEnabled ignores clicks for 500 ms after each one
            // (clickBlockTimeMS), as a player's quick double click would be; wait it out.
            yield return Sleep(0.7f);

            foreach (LeveledUpgradeDefinition def in sold)
            {
                UpgradeSkillItem row = RowOf(def);
                VButton button = row != null ? GetOr<VButton>(row, "upgradeButton", null) : null;
                for (int level = upgrades.GetLevel(def) + 1; level <= Target(def); level++)
                {
                    long before = wallet.GetRealCurrencyBalance(CurrencyType.SkillPoints);
                    int cost = def.GetCost(level);
                    bool clicked = Click(button);
                    yield return Sleep(0.6f);
                    if (!clicked)
                    {
                        Check(false, $"{def.Id}: the row's button refused the click for level {level} (button {(button == null ? "missing" : "interactable " + button.IsInteractable())})");
                        upgrades.TryLevelUp(def);
                    }

                    long after = wallet.GetRealCurrencyBalance(CurrencyType.SkillPoints);
                    Check(upgrades.GetLevel(def) == level && before - after == cost,
                        $"Bought {def.Id} level {level} for {cost} SP (now level {upgrades.GetLevel(def)}, paid {before - after})");
                }

                if (def == sweep && L == 2)
                    continue;

                Check(upgrades.GetLevel(def) == def.MaxLevel && !upgrades.CanLevelUp(def), $"{def.Id} is maxed at {def.MaxLevel}");
                long maxedBefore = wallet.GetRealCurrencyBalance(CurrencyType.SkillPoints);
                yield return Sleep(0.6f);
                Click(button);
                yield return Frames(2);
                Check(wallet.GetRealCurrencyBalance(CurrencyType.SkillPoints) == maxedBefore, $"A click on maxed {def.Id} costs nothing");
            }

            long end = wallet.GetRealCurrencyBalance(CurrencyType.SkillPoints);
            Check(end == balance0, $"Exactly the listed prices were paid: balance back to {balance0} (is {end})");
            string header = TextOf(GetOr<object>(view, "skillPointsText", null)) ?? "(none)";
            Check(new string(header.Where(char.IsDigit).ToArray()) == end.ToString(CultureInfo.InvariantCulture), $"The header shows {end} SP ('{header}')");

            yield return Sleep(0.6f);
            yield return Shot($"upgrades_level{L}_bought");
            ScrollRect scroll = view.GetComponentInChildren<ScrollRect>(true);
            if (scroll != null)
            {
                scroll.verticalNormalizedPosition = 0f;
                Canvas.ForceUpdateCanvases();
                yield return Sleep(0.4f);
                yield return Shot($"upgrades_level{L}_bought_bottom");
                scroll.verticalNormalizedPosition = 1f;
            }

            panels.ToggleUpgrades();
            yield return Wait(() => !view.IsShown, 5, "upgrades screen closed");
            yield return Sleep(0.4f);
            EndStep();
        }

        // =========================================================================================
        // 4. Task rewards
        // =========================================================================================

        private sealed class RewardState
        {
            public long Points;
            public int Slots;
            public bool Sprint;
            public float SprintMultiplier;
            public float Sight;
            public bool Levitate;
            public readonly Dictionary<SkillId, float> Multipliers = new Dictionary<SkillId, float>();
        }

        private static RewardState ReadRewards()
        {
            var state = new RewardState();
            IWalletService wallet = Resolve<IWalletService>();
            CardHand hand = FindAny<CardHand>();
            CameraPanController pan = Resolve<CameraPanController>();
            IPlayerSight sight = Resolve<IPlayerSight>();
            ISkillService skills = Resolve<ISkillService>();
            ISkillCooldownModifiers mods = Resolve<ISkillCooldownModifiers>();

            state.Points = wallet?.GetRealCurrencyBalance(CurrencyType.SkillPoints) ?? -1;
            state.Slots = hand != null ? hand.SlotCount : -1;
            state.Sprint = pan != null && pan.SprintUnlocked;
            state.SprintMultiplier = pan?.SprintMultiplierOverride ?? 0f;
            try
            {
                state.Sight = sight?.ClearRadius ?? -1f;
            }
            catch (Exception)
            {
                state.Sight = -1f;
            }

            state.Levitate = skills != null && skills.IsUnlocked(SkillId.Levitate);
            foreach (SkillId id in Enum.GetValues(typeof(SkillId)))
                state.Multipliers[id] = mods?.GetMultiplier(id) ?? 1f;
            return state;
        }

        private static IEnumerator SkillsTasks()
        {
            int L = SkillsLevel;
            BeginStep("4", $"Level {L} tasks: every reward takes effect");

            UpgradeCatalog catalog = Resolve<UpgradeCatalog>();
            IUpgradeService upgrades = Resolve<IUpgradeService>();
            ISkillService skills = Resolve<ISkillService>();

            foreach (OneTimeUpgradeDefinition task in catalog.OneTimes.Where(t => t != null))
            {
                Check(upgrades.IsAvailable(task), $"Task {task.Id} can be done in level {L}");
                if (upgrades.IsUnlocked(task))
                {
                    Note("INFO", $"Task {task.Id} was already claimed in this save");
                    continue;
                }

                RewardState before = ReadRewards();
                upgrades.DebugForceUnlock(task);
                yield return Frames(3);
                yield return Sleep(0.3f);
                RewardState after = ReadRewards();

                Check(upgrades.IsUnlocked(task), $"Task {task.Id} claimed");
                float v = task.Value;
                switch (task.Kind)
                {
                    case OneTimeUpgradeKind.SkillPointsGrant:
                        Check(after.Points - before.Points == Mathf.RoundToInt(v), $"{task.Id}: +{Mathf.RoundToInt(v)} SP (got {after.Points - before.Points})");
                        break;

                    case OneTimeUpgradeKind.HandSlotBonus:
                        Check(after.Slots - before.Slots == Mathf.RoundToInt(v), $"{task.Id}: hand {before.Slots} -> {after.Slots} slots (+{Mathf.RoundToInt(v)} expected)");
                        break;

                    case OneTimeUpgradeKind.Sprint:
                        Check(after.Sprint && Mathf.Abs(after.SprintMultiplier - upgrades.MaxUnlocked(catalog, OneTimeUpgradeKind.Sprint)) < 0.001f,
                            $"{task.Id}: sprint on, x{after.SprintMultiplier:0.##} (value {v:0.##})");
                        // 0 means the task sets no speed of its own and the camera's authored multiplier
                        // applies (SprintUpgradeApplier); level 2's Sugar rush sets 1.8.
                        float design = L == 2 ? 1.8f : 1.5f;
                        CameraPanSettings panSettings = Resolve<CameraPanSettings>();
                        float effective = v > 0f ? v : panSettings?.SprintMultiplier ?? 0f;
                        Observe(Mathf.Abs(effective - design) < 0.001f,
                            $"{task.Id}: level {L} sprint x{effective:0.##} ({(v > 0f ? "the task's own" : "the camera's authored one; the task sets none")}; design: x{design:0.#})");
                        break;

                    case OneTimeUpgradeKind.UnlockLevitate:
                        Check(after.Levitate && !before.Levitate, $"{task.Id}: Levitate unlocked (raises up to {v:0} cards)");
                        break;

                    case OneTimeUpgradeKind.AllSkillsCooldownReduction:
                        foreach (SkillId id in after.Multipliers.Keys)
                            Check(Mathf.Abs(after.Multipliers[id] - before.Multipliers[id] * (1f - v)) < 0.001f,
                                $"{task.Id}: {id} cooldown x{before.Multipliers[id]:0.###} -> x{after.Multipliers[id]:0.###} (-{v:P0})");
                        break;

                    case OneTimeUpgradeKind.CardMagnetCooldownReduction:
                    case OneTimeUpgradeKind.SmartAlbumOpenCooldownReduction:
                    case OneTimeUpgradeKind.HandSortCooldownReduction:
                    case OneTimeUpgradeKind.MuscleMemoryCooldownReduction:
                        SkillId target = task.Kind == OneTimeUpgradeKind.CardMagnetCooldownReduction ? SkillId.CardMagnet
                            : task.Kind == OneTimeUpgradeKind.SmartAlbumOpenCooldownReduction ? SkillId.SmartAlbumOpen
                            : task.Kind == OneTimeUpgradeKind.HandSortCooldownReduction ? SkillId.HandSort
                            : SkillId.MuscleMemory;
                        Check(Mathf.Abs(after.Multipliers[target] - before.Multipliers[target] * (1f - v)) < 0.001f,
                            $"{task.Id}: {target} cooldown x{before.Multipliers[target]:0.###} -> x{after.Multipliers[target]:0.###} (-{v:P0})");
                        break;

                    case OneTimeUpgradeKind.SightRadiusBonus:
                        yield return Sleep(1.5f);
                        after = ReadRewards();
                        Observe(Mathf.Abs(after.Sight - before.Sight - v) < 0.05f, $"{task.Id}: sight radius {before.Sight:0.##} -> {after.Sight:0.##} (+{v:0.##} expected)");
                        break;

                    case OneTimeUpgradeKind.CardMagnetBonus:
                        Note("INFO", $"{task.Id}: Card Magnet pulls +{v:0} (checked in use)");
                        break;

                    default:
                        Note("INFO", $"{task.Id}: {task.Kind} claimed (value {v:0.##})");
                        break;
                }
            }

            CardHand hand = FindAny<CardHand>();
            Observe(hand != null && hand.SlotCount <= 15, $"Hand holds {hand?.SlotCount} cards after every reward (design: up to 15)");
            if (L == 2 || catalog.OneTimes.Any(t => t != null && t.Kind == OneTimeUpgradeKind.UnlockLevitate))
                Check(skills.IsUnlocked(SkillId.Levitate), $"Levitate is usable in level {L}");
            else
                Note("INFO", $"No level {L} task unlocks Levitate (usable: {skills.IsUnlocked(SkillId.Levitate)})");

            IGameplayPanels panels = SceneResolve<IGameplayPanels>();
            panels.ToggleUpgrades();
            UpgradesView view = null;
            yield return Wait(() => (view = FindAll<UpgradesView>().FirstOrDefault(v => v.IsShown)) != null, 5, "upgrades screen shown");
            if (view != null)
            {
                yield return Sleep(0.8f);
                CheckNoRawText(view.gameObject, "upgrades screen (tasks claimed)");
                ScrollRect scroll = view.GetComponentInChildren<ScrollRect>(true);
                if (scroll != null)
                {
                    scroll.verticalNormalizedPosition = 0f;
                    Canvas.ForceUpdateCanvases();
                    yield return Sleep(0.4f);
                }

                yield return Shot($"upgrades_level{L}_tasks_claimed");
                if (scroll != null)
                    scroll.verticalNormalizedPosition = 1f;
                panels.ToggleUpgrades();
                yield return Wait(() => !view.IsShown, 5, "upgrades screen closed");
                yield return Sleep(0.4f);
            }

            EndStep();
        }

        // =========================================================================================
        // 4b. The hand fan with every slot the tasks gave (Deep pockets V: 15 cards)
        // =========================================================================================

        private static IEnumerator SkillsHandFan()
        {
            BeginStep("4b", "Hand fan at full capacity");

            CardHand hand = FindAny<CardHand>();
            Camera cam = MainCamera();
            if (!Check(hand != null && cam != null, "Hand and room camera found"))
            {
                EndStep();
                yield break;
            }

            yield return DismissLetters();
            yield return Wait(() => WorldInteractionLock.RoomIsLive, 20, "room live", quiet: true);
            EmptyHand(hand);
            yield return Frames(2);

            CardHandLayout layoutBefore = hand.Layout;
            if (hand.Layout != CardHandLayout.Fan)
                hand.ToggleLayout();

            Camera heldCam = FindAll<Camera>().FirstOrDefault(c => c.name == "HeldCardsCamera");
            Transform fanAnchor = GetOr<Transform>(hand, "fanAnchor", null);
            Note("INFO", $"Room camera fov {cam.fieldOfView:0.#}, near {cam.nearClipPlane:0.###}; HeldCardsCamera " +
                         (heldCam == null ? "not found" : $"fov {heldCam.fieldOfView:0.#}, near {heldCam.nearClipPlane:0.###}, parent {(heldCam.transform.parent != null ? heldCam.transform.parent.name : "none")}, local {F(heldCam.transform.localPosition)}") +
                         (fanAnchor == null ? "; fan anchor not found" : $"; fan anchor in camera space {F(cam.transform.InverseTransformPoint(fanAnchor.position))}"));

            // A normal hand first (5 cards), to compare the full one with what players see every day.
            int small = Mathf.Min(5, hand.SlotCount);
            bool smallShot = small >= hand.SlotCount;
            foreach (Card card in FloorCards().OrderBy(c => (c.transform.position - cam.transform.position).sqrMagnitude))
            {
                if (hand.IsFull)
                    break;

                hand.PickUp(card);
                yield return null;
                if (!smallShot && hand.Cards.Count == small)
                {
                    smallShot = true;
                    yield return Sleep(1.2f);
                    foreach (Vector2Int size in ShotSizes())
                    {
                        int offSmall = CardsOffScreen(hand.Cards, cam, size.x / (float)size.y, out float worstSmall);
                        Note("INFO", $"Fan at {small} cards, {size.x}x{size.y}: {offSmall} card(s) reach past the screen edge" +
                                     (offSmall > 0 ? $" (by up to {worstSmall * 100f:0.#}% of the half-screen)" : ""));
                    }

                    ShootHand(hand, cam, $"hand_fan_{small}_cards");
                }
            }

            yield return Sleep(1.2f);

            int count = hand.Cards.Count;
            float maxFan = GetOr(hand, "maxFanAngle", 40f);
            float perCard = GetOr(hand, "anglePerCard", 9f);
            float total = count > 1 ? Mathf.Min(maxFan, perCard * (count - 1)) : 0f;
            Check(count == hand.SlotCount && hand.Layout == CardHandLayout.Fan, $"Fan holds {count} of {hand.SlotCount} slots");
            Note("INFO", $"Fan at {count} cards: {total:0.#} degrees in all, {(count > 1 ? total / (count - 1) : 0f):0.##} between cards " +
                         $"(at 10 cards: {Mathf.Min(maxFan, perCard * 9f) / 9f:0.##})");

            foreach (Vector2Int size in ShotSizes())
            {
                int off = CardsOffScreen(hand.Cards, cam, size.x / (float)size.y, out float worst);
                Observe(off == 0, $"Fan at {count} cards, {size.x}x{size.y}: {off} card(s) reach past the screen edge" +
                                  (off > 0 ? $" (by up to {worst * 100f:0.#}% of the half-screen)" : ""));
            }

            ShootHand(hand, cam, $"hand_fan_{count}_cards");

            if (hand.Layout != layoutBefore)
                hand.ToggleLayout();
            EmptyHand(hand);
            yield return Frames(2);
            EndStep();
        }

        /// <summary>
        /// The held cards are drawn by an overlay camera that a manual render of the room camera
        /// leaves out, so the room camera draws their layer for these shots (same position, same
        /// field of view, so the fan sits where the player sees it).
        /// </summary>
        private static void ShootHand(CardHand hand, Camera cam, string name)
        {
            int layer = LayerMask.NameToLayer("HeldCard");
            if (layer < 0 && hand.Cards.Count > 0)
                layer = hand.Cards[0].gameObject.layer;
            int mask = cam.cullingMask;
            float near = cam.nearClipPlane;
            try
            {
                if (layer >= 0)
                    cam.cullingMask = mask | (1 << layer);
                cam.nearClipPlane = Mathf.Min(near, 0.01f);
                foreach (Vector2Int size in ShotSizes())
                    ShootNow(name, size.x, size.y, cam);
            }
            catch (Exception e)
            {
                Note("INFO", $"(hand fan shot failed: {e.GetType().Name}: {e.Message})");
            }
            finally
            {
                cam.cullingMask = mask;
                cam.nearClipPlane = near;
            }
        }

        /// <summary>
        /// Cards with a corner past the edge of a picture of the given aspect, and how far the worst
        /// one goes (in parts of the half-screen). The corners are the card's own (its mesh's bounds in
        /// its own space), not its world box, which grows when the card is turned towards a tilted
        /// camera and would put cards off screen that are not.
        /// </summary>
        private static int CardsOffScreen(IEnumerable<Card> cards, Camera view, float aspect, out float worst)
        {
            worst = 0f;
            Matrix4x4 viewProjection = Matrix4x4.Perspective(view.fieldOfView, aspect, Mathf.Min(view.nearClipPlane, 0.01f), view.farClipPlane)
                                       * view.worldToCameraMatrix;
            int off = 0;
            foreach (Card card in cards)
            {
                if (card == null)
                    continue;

                MeshRenderer renderer = GetOr<MeshRenderer>(card, "_renderer", null);
                if (renderer == null)
                    renderer = card.GetComponentInChildren<MeshRenderer>();
                MeshFilter filter = renderer != null ? renderer.GetComponent<MeshFilter>() : null;

                Bounds local;
                Transform space;
                if (filter != null && filter.sharedMesh != null)
                {
                    local = filter.sharedMesh.bounds;
                    space = filter.transform;
                }
                else
                {
                    var box = card.GetComponent<BoxCollider>();
                    if (box == null)
                        continue;

                    local = new Bounds(box.center, box.size);
                    space = card.transform;
                }

                bool isOff = false;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = local.center + Vector3.Scale(local.extents,
                        new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                    Vector3 world = space.TransformPoint(corner);
                    Vector4 clip = viewProjection * new Vector4(world.x, world.y, world.z, 1f);
                    if (clip.w <= 0f)
                    {
                        isOff = true;
                        worst = Mathf.Max(worst, 9f);
                        continue;
                    }

                    float past = Mathf.Max(Mathf.Abs(clip.x / clip.w), Mathf.Abs(clip.y / clip.w)) - 1f;
                    if (past > 0f)
                    {
                        isOff = true;
                        worst = Mathf.Max(worst, past);
                    }
                }

                if (isOff)
                    off++;
            }

            return off;
        }

        // =========================================================================================
        // 5. Skills in use
        // =========================================================================================

        private static List<Card> FloorCards()
        {
            ICardCatalog catalog = Resolve<ICardCatalog>();
            return FindAll<Card>().Where(c => c != null && c.gameObject.activeInHierarchy && !c.IsHeld && !CardStackContainer.IsStored(c)
                                              && c.Identity != null && c.GetComponentInParent<Vesolovsky.Game.Letters.EpilogueCard>() == null
                                              && (catalog?.FindSet(c.Identity.SetId)?.CountsTowardCollection ?? false)
                                              && c.GetComponent<LevitatingCard>() == null)
                .ToList();
        }

        private static void CheckCooldown(SkillId id, SkillDefinition def, int level)
        {
            ISkillService skills = Resolve<ISkillService>();
            ISkillCooldownModifiers mods = Resolve<ISkillCooldownModifiers>();
            float expected = def.GetCooldown(level) * (mods?.GetMultiplier(id) ?? 1f);
            SkillCooldownSnapshot? snapshot = null;
            foreach (SkillCooldownSnapshot s in skills.GetActiveCooldowns())
            {
                if (s.Id == id)
                    snapshot = s;
            }

            Check(snapshot.HasValue && Mathf.Abs(snapshot.Value.Total - expected) < 0.05f,
                $"{id} cooldown started at {(snapshot.HasValue ? snapshot.Value.Total.ToString("0.##", CultureInfo.InvariantCulture) : "none")} s " +
                $"({def.GetCooldown(level):0.##} s x {mods?.GetMultiplier(id) ?? 1f:0.###} = {expected:0.##} expected)");
        }

        private static IEnumerator SkillsInUse()
        {
            BeginStep("5", "Every skill in use, with its cooldown");

            UpgradeCatalog catalog = Resolve<UpgradeCatalog>();
            IUpgradeService upgrades = Resolve<IUpgradeService>();
            ISkillService skills = Resolve<ISkillService>();
            ICardAlbum album = Resolve<ICardAlbum>();
            CardHand hand = FindAny<CardHand>();
            Camera cam = MainCamera();

            yield return DismissLetters();
            yield return Wait(() => WorldInteractionLock.RoomIsLive, 20, "room live", quiet: true);
            EmptyHand(hand);
            yield return Frames(2);

            // ---- Card Magnet ----
            SkillDefinition magnet = catalog.FindSkill(SkillId.CardMagnet);
            List<Card> floor = FloorCards();
            IGrouping<string, Card> richest = floor.GroupBy(c => c.Identity.SetId).OrderByDescending(g => g.Count()).FirstOrDefault();
            if (Check(magnet != null && richest != null, $"Card Magnet defined and a set lies on the floor ({richest?.Key}, {richest?.Count()} cards)"))
            {
                Card seed = richest.OrderBy(c => (c.transform.position - cam.transform.position).sqrMagnitude).First();
                hand.PickUp(seed);
                yield return Frames(2);

                int level = upgrades.GetLevel(magnet);
                int want = Mathf.RoundToInt(magnet.GetValue(level)) + Mathf.Max(0, Mathf.RoundToInt(upgrades.SumUnlocked(catalog, OneTimeUpgradeKind.CardMagnetBonus)));
                int expect = Math.Min(want, Math.Min(hand.FreeSlots, richest.Count() - 1));
                int before = hand.Cards.Count;
                skills.DebugResetCooldowns();
                bool ok = skills.TryActivate(SkillId.CardMagnet);
                yield return Sleep(1.2f);
                int gained = hand.Cards.Count - before;
                Check(ok && gained == expect, $"Card Magnet level {level}: pulled {gained}, expected {expect} (value {magnet.GetValue(level):0} + bonus, {hand.FreeSlots + gained} free slots)");
                Check(hand.Cards.All(c => c.Identity.SetId == seed.Identity.SetId), "Every pulled card is of the selected card's set");
                CheckCooldown(SkillId.CardMagnet, magnet, level);
                Check(!skills.TryActivate(SkillId.CardMagnet), "Card Magnet refuses a second cast while cooling down");
            }

            // ---- Hand Sort ----
            SkillDefinition sort = catalog.FindSkill(SkillId.HandSort);
            if (Check(sort != null, "Hand Sort defined"))
            {
                while (hand.FreeSlots < 3 && hand.Cards.Count > 2)
                {
                    Card extra = hand.Cards[0];
                    hand.TryRemove(extra);
                    Object.Destroy(extra.gameObject);
                }

                string mainSet = hand.Cards.Count > 0 ? hand.Cards[0].Identity.SetId : null;
                foreach (Card other in FloorCards().Where(c => c.Identity.SetId != mainSet).GroupBy(c => c.Identity.SetId).Take(2).SelectMany(g => g.Take(2)).Take(3))
                {
                    if (hand.FreeSlots > 0)
                        hand.PickUp(other);
                }

                yield return Frames(2);
                List<Card> expected = ExpectedSort(hand.Cards);
                skills.DebugResetCooldowns();
                bool ok = skills.TryActivate(SkillId.HandSort);
                yield return Sleep(0.6f);
                Check(ok && hand.Cards.Select(c => CardRef.From(c.Identity)).SequenceEqual(expected.Select(c => CardRef.From(c.Identity))),
                    $"Hand Sort: [{string.Join(" ", hand.Cards.Select(c => CardRef.From(c.Identity)))}] (expected [{string.Join(" ", expected.Select(c => CardRef.From(c.Identity)))}])");
                CheckCooldown(SkillId.HandSort, sort, upgrades.GetLevel(sort));
            }

            // ---- Smart Album Open ----
            SkillDefinition smart = catalog.FindSkill(SkillId.SmartAlbumOpen);
            CardAlbumView albumView = RoomAlbum();
            if (Check(smart != null && albumView != null && hand.Cards.Count > 0, "Smart Album Open defined, an album and a card in hand"))
            {
                Card target = hand.Cards.OrderByDescending(c => c.Identity.Number).First();
                hand.BringToTop(target);
                hand.Select(target);
                yield return Frames(2);
                Check(hand.SelectedCard == target, $"{CardRef.From(target.Identity)} is the selected card");
                int page = AlbumLayout.PageOfSlot(target.Identity.Number - 1);
                skills.DebugResetCooldowns();
                bool ok = skills.TryActivate(SkillId.SmartAlbumOpen);
                ICardAlbumViewModel vm = AlbumVm(albumView);
                yield return Wait(() => vm.IsOpen.Value, 5, "album opened by Smart Album Open");
                yield return Sleep(1.6f);
                AlbumSetButton open = GetOr<AlbumSetButton>(albumView, "_openSet", null);
                AlbumPageStrip strip = GetOr<AlbumPageStrip>(albumView, "pages", null);
                Check(ok && vm.IsOpen.Value && open != null && open.Set != null && open.Set.SetId == target.Identity.SetId && strip != null && strip.PageIndex == page,
                    $"Smart Album Open on {CardRef.From(target.Identity)}: album open {vm.IsOpen.Value}, set {open?.Set?.SetId}, page {strip?.PageIndex} (expected {page})");
                yield return Shot("smart_album_open", new Vector2Int(1920, 1080), new Vector2Int(1280, 800));
                CheckCooldown(SkillId.SmartAlbumOpen, smart, upgrades.GetLevel(smart));
                yield return CloseAlbum(albumView);
            }

            // ---- Levitate ----
            SkillDefinition levitate = catalog.FindSkill(SkillId.Levitate);
            bool levitateUsable = levitate != null && skills.IsUnlocked(SkillId.Levitate);
            if (SkillsLevel == 2 ? Check(levitateUsable, "Levitate defined in level 2 and unlocked") : levitateUsable)
                yield return LevitateTry(levitate, upgrades, skills, hand, cam);
            else if (SkillsLevel != 2)
                Note("INFO", $"Levitate not usable in level {SkillsLevel} (defined {levitate != null}); not cast");

            // ---- Clean Sweep (level 2) / Muscle Memory (level 1) ----
            SkillDefinition sweep = catalog.FindSkill(SkillId.MuscleMemory);
            if (SkillsLevel != 2)
            {
                if (Check(sweep != null && !sweep.FiresInstantly, "Muscle Memory defined (a timed window)"))
                    yield return MuscleMemoryTry(sweep, upgrades, skills, album, hand);
            }
            else if (Check(sweep != null && sweep.FiresInstantly, "Clean Sweep defined"))
            {
                yield return CleanSweepTry(sweep, upgrades, skills, album, hand, "level 1");

                // The rest of its levels, then the top one.
                while (upgrades.GetLevel(sweep) < sweep.MaxLevel)
                {
                    Resolve<IWalletService>().AddRealCurrency(CurrencyType.SkillPoints, sweep.GetCost(upgrades.GetLevel(sweep) + 1));
                    Check(upgrades.TryLevelUp(sweep), $"Clean Sweep bought to level {upgrades.GetLevel(sweep)}");
                }

                yield return CleanSweepTry(sweep, upgrades, skills, album, hand, "top level");
            }

            // Every skill cooling down at once, on the HUD.
            yield return Sleep(0.5f);
            yield return Shot("hud_skills_cooling_down");
            EmptyHand(hand);
            EndStep();
        }

        private static List<Card> ExpectedSort(IReadOnlyList<Card> cards)
        {
            return cards.GroupBy(c => c.Identity != null ? c.Identity.SetId : string.Empty)
                .Select(g => new KeyValuePair<string, List<Card>>(g.Key, g.OrderBy(c => c.Identity != null ? c.Identity.Number : 0).ToList()))
                .OrderByDescending(kv => kv.Value.Count)
                .ThenBy(kv => kv.Key, StringComparer.Ordinal)
                .SelectMany(kv => kv.Value)
                .ToList();
        }

        private static IEnumerator LevitateTry(SkillDefinition levitate, IUpgradeService upgrades, ISkillService skills, CardHand hand, Camera cam)
        {
            ILevitateTargeting targeting = Resolve<ILevitateTargeting>();
            UpgradeCatalog catalog = Resolve<UpgradeCatalog>();
            int cap = Mathf.Max(Resolve<LevitateSettings>()?.MaxCards ?? 0, Mathf.RoundToInt(upgrades.MaxUnlocked(catalog, OneTimeUpgradeKind.UnlockLevitate)));
            Vector3 start = cam.transform.position;

            // Groups of one set lying close together, densest first: stand beside one so there is
            // something within reach to raise.
            List<Card> floor = FloorCards();
            var groups = new List<KeyValuePair<Card, int>>();
            foreach (IGrouping<string, Card> set in floor.GroupBy(c => c.Identity.SetId))
            {
                List<Card> cards = set.ToList();
                Card best = null;
                int bestCount = 0;
                foreach (Card c in cards)
                {
                    int count = cards.Count(o => HorizontalDistance(o.transform.position, c.transform.position) < 1.2f);
                    if (count > bestCount)
                    {
                        bestCount = count;
                        best = c;
                    }
                }

                if (best != null && bestCount >= 2 && cards.Count > bestCount)
                    groups.Add(new KeyValuePair<Card, int>(best, bestCount));
            }

            List<Card> targets = null;
            Card anchor = null;
            foreach (KeyValuePair<Card, int> group in groups.OrderByDescending(g => g.Value).Take(6))
            {
                EmptyHand(hand);
                yield return Frames(1);

                anchor = group.Key;
                Vector3 spot = anchor.transform.position;
                cam.transform.position = new Vector3(spot.x, start.y, spot.z - 0.5f);
                yield return Frames(5);
                yield return Sleep(0.4f);

                // The card to read the set from: the copy farthest from the group, so the group stays down.
                Card key = floor.Where(o => o != null && !o.IsHeld && o.Identity.SetId == anchor.Identity.SetId)
                    .OrderByDescending(o => HorizontalDistance(o.transform.position, spot)).First();
                hand.PickUp(key);
                yield return Frames(2);

                targets = targeting.FindTargets();
                Note("INFO", $"Levitate from {F(cam.transform.position)} with {CardRef.From(key.Identity)} selected: {targets.Count} target(s) (group of {group.Value})");
                if (targets.Count > 0)
                    break;
            }

            if (targets == null || targets.Count == 0)
            {
                Observe(false, "Levitate: no spot found with cards of the selected set within reach; not cast");
                cam.transform.position = start;
                EmptyHand(hand);
                yield break;
            }

            var heights = targets.ToDictionary(t => t, t => t.transform.position.y);
            skills.DebugResetCooldowns();
            bool ok = skills.TryActivate(SkillId.Levitate);
            yield return Frames(3);
            int raised = FindAll<LevitatingCard>().Count;
            Check(ok && raised == targets.Count && (cap <= 0 || raised <= cap), $"Levitate raised {raised} cards (targets {targets.Count}, cap {cap})");
            CheckCooldown(SkillId.Levitate, levitate, upgrades.GetLevel(levitate));
            yield return Sleep(1.2f);
            yield return Shot("levitate", new Vector2Int(1920, 1080));

            yield return Wait(() => FindAll<LevitatingCard>().Count == 0, 40, "levitated cards back down");
            yield return Sleep(2f);
            var lost = heights.Where(kv => kv.Key == null || kv.Key.transform.position.y < kv.Value - 0.5f).ToList();
            Check(lost.Count == 0, $"Every raised card came back down where it can be found ({lost.Count} not)");

            EmptyHand(hand);
            cam.transform.position = start;
            yield return Frames(2);
        }

        private static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            a.y = 0f;
            b.y = 0f;
            return Vector3.Distance(a, b);
        }

        /// <summary>
        /// Level 1's Muscle Memory: while its window is open a spare thrown with nothing aimed at
        /// flies into the duplicate box (the input controller asks the duplicate service first,
        /// as done here); once it closes, throws land on the floor again and the cooldown runs.
        /// </summary>
        private static IEnumerator MuscleMemoryTry(SkillDefinition memory, IUpgradeService upgrades, ISkillService skills, ICardAlbum album, CardHand hand)
        {
            EmptyHand(hand);
            yield return Frames(2);

            int level = upgrades.GetLevel(memory);
            float window = memory.GetValue(level);
            IDuplicateCards duplicates = Resolve<IDuplicateCards>();

            List<Card> pair = FloorCards().GroupBy(c => CardRef.From(c.Identity))
                .Where(g => g.Count() == 2 && !album.Contains(g.Key))
                .Select(g => g.ToList())
                .FirstOrDefault();
            if (!Check(pair != null && duplicates != null, "Muscle Memory: a duplicated card lies on the floor"))
                yield break;

            hand.PickUp(pair[0]);
            hand.PickUp(pair[1]);
            yield return Frames(3);

            Card spare = pair.FirstOrDefault(c => c != null && duplicates.IsSpare(c));
            if (!Check(spare != null, $"Muscle Memory: one of the two copies of {CardRef.From(pair[0].Identity)} in hand is the spare"))
            {
                EmptyHand(hand);
                yield break;
            }

            Check(!duplicates.AutoStoresThrownDuplicates, "Before the cast a free throw would land on the floor");
            hand.Select(spare);
            skills.DebugResetCooldowns();
            bool ok = skills.TryActivate(SkillId.MuscleMemory);
            Check(ok && skills.IsActive(SkillId.MuscleMemory) && duplicates.AutoStoresThrownDuplicates,
                $"Muscle Memory level {level}: cast, window open ({skills.GetActiveRemaining(SkillId.MuscleMemory):0.#} of {window:0.#} s)");
            CheckCooldown(SkillId.MuscleMemory, memory, level);

            int stored0 = CardStackContainer.StoredCards.Values.Sum();
            if (!duplicates.TryAutoStore(hand, hand.SelectedCard))
                hand.ThrowSelected();
            yield return Sleep(2.5f);
            Check(CardStackContainer.IsStored(spare) && CardStackContainer.StoredCards.Values.Sum() == stored0 + 1,
                "Muscle Memory: the spare thrown during the window flew into the box");
            yield return Shot("muscle_memory_level1", new Vector2Int(1920, 1080));

            yield return Wait(() => !skills.IsActive(SkillId.MuscleMemory), window + 3f, "Muscle Memory window closed");
            Check(!skills.IsActive(SkillId.MuscleMemory) && !duplicates.AutoStoresThrownDuplicates && skills.GetCooldownRemaining(SkillId.MuscleMemory) > 0f,
                $"Muscle Memory: the window closed after about {window:0.#} s, free throws land on the floor again, the cooldown runs");
            EmptyHand(hand);
            yield return Frames(2);
        }

        private static IEnumerator CleanSweepTry(SkillDefinition sweep, IUpgradeService upgrades, ISkillService skills, ICardAlbum album, CardHand hand, string label)
        {
            EmptyHand(hand);
            yield return Frames(2);

            int level = upgrades.GetLevel(sweep);
            int cap = Mathf.Max(1, Mathf.RoundToInt(sweep.GetValue(level)));

            // Nothing spare in hand: no cast, no cooldown spent.
            Card single = FloorCards().FirstOrDefault(c => CardRegistry.CountOf(CardRef.From(c.Identity)) == 1 && !album.Contains(CardRef.From(c.Identity)));
            if (single != null)
            {
                hand.PickUp(single);
                yield return Frames(2);
                skills.DebugResetCooldowns();
                Check(!skills.TryActivate(SkillId.MuscleMemory) && skills.GetCooldownRemaining(SkillId.MuscleMemory) <= 0f,
                    $"Clean Sweep ({label}) with no spare in hand does not fire and costs no cooldown");
                EmptyHand(hand);
                yield return Frames(2);
            }

            // Both copies of a few duplicated cards: one of each pair is spare.
            var pairs = FloorCards().GroupBy(c => CardRef.From(c.Identity))
                .Where(g => g.Count() == 2 && !album.Contains(g.Key))
                .Take(Math.Min(hand.SlotCount / 2, cap + 1))
                .Select(g => g.ToList())
                .ToList();

            if (!Check(pairs.Count > 0, $"Clean Sweep ({label}): duplicated cards lie on the floor ({pairs.Count} pairs taken)"))
                yield break;

            foreach (List<Card> pair in pairs)
            {
                hand.PickUp(pair[0]);
                hand.PickUp(pair[1]);
            }

            yield return Frames(2);
            int stored0 = CardStackContainer.StoredCards.Values.Sum();
            int before = hand.Cards.Count;
            skills.DebugResetCooldowns();
            bool ok = skills.TryActivate(SkillId.MuscleMemory);
            yield return Sleep(3f);

            int stored = pairs.Sum(p => p.Count(c => c != null && CardStackContainer.IsStored(c)));
            int expected = Math.Min(pairs.Count, cap);
            Check(ok && stored == expected && hand.Cards.Count == before - stored,
                $"Clean Sweep ({label}, level {level}, up to {cap}): {pairs.Count} pairs in hand, {stored} spares sent to the box (expected {expected}), hand {before} -> {hand.Cards.Count}");
            Check(pairs.All(p => p.Count(c => c != null && CardStackContainer.IsStored(c)) <= 1), "No pair lost both copies to the box");
            Check(CardStackContainer.StoredCards.Values.Sum() - stored0 == stored, "The boxes hold exactly the swept cards more");
            CheckCooldown(SkillId.MuscleMemory, sweep, level);
            yield return Shot($"clean_sweep_{label.Replace(' ', '_')}", new Vector2Int(1920, 1080));
            EmptyHand(hand);
            yield return Frames(2);
        }

        // =========================================================================================
        // 6. Kept through the menu and through quitting
        // =========================================================================================

        private static string UpgradeSnapshot()
        {
            UpgradeCatalog catalog = Resolve<UpgradeCatalog>();
            IUpgradeService upgrades = Resolve<IUpgradeService>();
            IWalletService wallet = Resolve<IWalletService>();
            CardHand hand = FindAny<CardHand>();
            CameraPanController pan = Resolve<CameraPanController>();
            if (catalog == null || upgrades == null)
                return "(no upgrade services)";

            var parts = new List<string>();
            foreach (LeveledUpgradeDefinition d in catalog.Permanents.Cast<LeveledUpgradeDefinition>().Concat(catalog.Skills).Concat(catalog.CarriedOver))
            {
                if (d != null)
                    parts.Add($"{d.Id}={upgrades.GetLevel(d)}");
            }

            foreach (OneTimeUpgradeDefinition t in catalog.OneTimes)
            {
                if (t != null)
                    parts.Add($"{t.Id}:{(upgrades.IsUnlocked(t) ? "claimed" : "open")}");
            }

            parts.Add($"SP={wallet?.GetRealCurrencyBalance(CurrencyType.SkillPoints)}");
            parts.Add($"slots={hand?.SlotCount}");
            parts.Add($"sprint={pan?.SprintUnlocked}/{(pan?.SprintMultiplierOverride ?? 0f).ToString("0.##", CultureInfo.InvariantCulture)}");
            return string.Join(" ", parts);
        }

        private static IEnumerator SkillsAfterMenu()
        {
            BeginStep("6", "Menu and Continue: purchases and rewards kept");
            SetAutoSave(true);
            string before = UpgradeSnapshot();
            SetBag("skills.snapshot", before);
            Note("INFO", "Before: " + before);

            yield return ReturnToMenuThroughPause();
            if (!_fatal)
                yield return ContinueFromMenu("Continue");
            if (!_fatal)
            {
                yield return Sleep(1f);
                string after = UpgradeSnapshot();
                Check(after == before, $"Purchases and rewards after the menu are the same{(after == before ? "" : ": " + after)}");
                yield return Shot("hud_after_continue", new Vector2Int(1920, 1080));
                yield return ReturnToMenuThroughPause();
            }

            EndStep();
        }

        private static IEnumerator SkillsAfterRestart()
        {
            BeginStep("8", "After quitting: purchases and rewards kept");
            yield return ContinueFromMenu("Continue after restart");
            if (!_fatal)
            {
                yield return Sleep(1f);
                string before = Bag("skills.snapshot", "(none)");
                string after = UpgradeSnapshot();
                Check(after == before, $"Purchases and rewards after quitting are the same{(after == before ? "" : ": " + after + " vs " + before)}");

                IGameplayPanels panels = SceneResolve<IGameplayPanels>();
                panels?.ToggleUpgrades();
                yield return Sleep(1.2f);
                yield return Shot("upgrades_after_restart", new Vector2Int(1920, 1080));
                panels?.ToggleUpgrades();
                yield return Sleep(0.5f);
            }

            EndStep();
        }
    }
}
