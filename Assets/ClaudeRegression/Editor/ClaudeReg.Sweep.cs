using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using CardsChaos.Cards;
using CardsChaos.Cards.Album;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using Vesolovsky.Core.Services;
using Vesolovsky.Core.Services.Input;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Services.Stats;
using Vesolovsky.Game.Utils;
using Object = UnityEngine.Object;

namespace ClaudeRegression
{
    /// <summary>
    /// The "sweep" plan: a fresh game, then every card of level 1 and of level 2 is counted against
    /// the catalog (nothing missing, duplicates exactly the quota, the boxes big enough) and checked
    /// for reach: from some spot the player can walk to, at eye height, inside the tilt the camera
    /// allows, a pick ray reaches the card past nothing but other cards. A sample is then picked up
    /// with a real (simulated) mouse click, the way the player does it.
    /// </summary>
    public static partial class ClaudeReg
    {
        private static IEnumerator SweepSession()
        {
            yield return BootStep("1");
            yield return Guarded(() => NewGameStep("2", "sweep.slot"), "2", "New Game in an empty slot (Classic)");
            yield return Guarded(() => SweepRoom("3", GameLevels.First), "3", "Level 1: every card present, reachable and pickable");
            yield return Guarded(() => TravelDirect("4", GameLevels.Second), "4", "Straight to level 2 (the portal is not open in a new game)");
            yield return Guarded(() => SweepRoom("5", GameLevels.Second), "5", "Level 2: every card present, reachable and pickable");
        }

        // =========================================================================================
        // Travel without the portal
        // =========================================================================================

        private static IEnumerator TravelDirect(string id, int level)
        {
            BeginStep(id, $"Travel to level {level} through ILevelTravel");
            ILevelTravel travel = Resolve<ILevelTravel>();
            if (!Check(travel != null, "ILevelTravel is bound"))
            {
                Fatal("no level travel");
                EndStep();
                yield break;
            }

            string expected = GameLevels.SceneName(level);
            bool? done = null;
            TravelAsync(travel, level, r => done = r);
            yield return Wait(() => done.HasValue, 300, "TravelAsync finished");
            Check(done == true, $"TravelAsync({level}) -> {(done.HasValue ? done.Value.ToString() : "still running")}");

            yield return Wait(() => SceneLoaded(expected) && RoomReady(), 180, $"{expected} ready");
            if (!Check(_lastWaitOk, $"Arrived in {expected} (active '{ActiveSceneName}'{(_lastWaitOk ? "" : ", " + RoomNotReadyBecause())})"))
            {
                Fatal("travel failed");
                EndStep();
                yield break;
            }

            yield return Wait(() => WorldInteractionLock.RoomIsLive, 60, "room live", quiet: true);
            yield return Sleep(1.5f);
            yield return DismissLetters();
            Check(GameLevels.Of(CurrentSave) == level, $"The save is on level {GameLevels.Of(CurrentSave)}");
            yield return Shot($"level{level}_arrival");
            EndStep();
        }

        private static async void TravelAsync(ILevelTravel travel, int level, Action<bool> done)
        {
            try
            {
                done(await travel.TravelAsync(level));
            }
            catch (Exception e)
            {
                Note("FAIL", "TravelAsync threw: " + e);
                CountFailure();
                done(false);
            }
        }

        // =========================================================================================
        // The sweep of one room
        // =========================================================================================

        private sealed class SweepEntry
        {
            public Card Card;
            public CardRef Ref;
            public Vector3 Position;
            public bool Reachable;
            public bool PadReachable;
            public bool Direct;
            public Vector3 Eye;
            public Vector3 Point;
            public string Blocker;
            public int Viewpoints;
            public int PitchRejected;
            public float EyeDistance;
            public Vector3 NearestEye;
            public bool HasNearestEye;
        }

        private struct LookRange
        {
            public float Min;
            public float Max;
            public float HalfFov;
        }

        private static IEnumerator SweepRoom(string id, int level)
        {
            BeginStep(id, $"Level {level}: every card present, reachable and pickable");
            if (!Check(RoomLevel == level, $"In level {level} (room level {RoomLevel}, scene {ActiveSceneName})"))
            {
                EndStep();
                yield break;
            }

            yield return DismissLetters();
            yield return Wait(() => WorldInteractionLock.RoomIsLive, 30, "room live", quiet: true);
            yield return Sleep(2f);

            ICardCatalog catalog = Resolve<ICardCatalog>();
            ICardAlbum album = Resolve<ICardAlbum>();
            IPlayerStats stats = Resolve<IPlayerStats>();
            CardHand hand = FindAny<CardHand>();
            Camera cam = MainCamera();
            CameraPanSettings pan = Resolve<CameraPanSettings>();
            if (!Check(catalog != null && album != null && hand != null && cam != null && pan != null,
                    $"Room services found (catalog {catalog != null}, album {album != null}, hand {hand != null}, camera {cam != null}, pan settings {pan != null})"))
            {
                EndStep();
                yield break;
            }

            Scene scene = SceneManager.GetActiveScene();
            List<Card> all = FindAll<Card>().Where(c => c.gameObject.scene == scene).ToList();

            // ---- 1. Census against the catalog --------------------------------------------------
            var setsById = new Dictionary<string, CardSetDefinition>();
            foreach (CardSetDefinition set in catalog.Sets)
            {
                if (set != null)
                    setsById[set.SetId] = set;
            }

            List<CardSetDefinition> counting = catalog.Sets.Where(s => s != null && s.CountsTowardCollection).ToList();
            var copies = new Dictionary<CardRef, List<Card>>();
            var strangers = new List<string>();
            var inactive = new List<string>();
            var finalSetCards = new List<string>();

            foreach (Card card in all)
            {
                CardIdentity identity = card.GetComponent<CardIdentity>();
                if (identity == null)
                {
                    strangers.Add($"{PathOf(card.transform)}: no CardIdentity");
                    continue;
                }

                if (!setsById.TryGetValue(identity.SetId, out CardSetDefinition set))
                {
                    strangers.Add($"{identity.SetId}#{identity.Number} at {F(card.transform.position)}: set not in this level's catalog");
                    continue;
                }

                if (identity.Number < 1 || identity.Number > set.CardCount)
                {
                    strangers.Add($"{identity.SetId}#{identity.Number} at {F(card.transform.position)}: number outside 1..{set.CardCount}");
                    continue;
                }

                if (!set.CountsTowardCollection)
                {
                    finalSetCards.Add($"{identity.SetId}#{identity.Number} active {card.gameObject.activeInHierarchy} at {F(card.transform.position)}");
                    continue;
                }

                if (!card.gameObject.activeInHierarchy)
                {
                    inactive.Add($"{identity.SetId}#{identity.Number} at {PathOf(card.transform)}");
                    continue;
                }

                var key = new CardRef(identity.SetId, identity.Number);
                if (!copies.TryGetValue(key, out List<Card> list))
                    copies[key] = list = new List<Card>();
                list.Add(card);
            }

            Check(strangers.Count == 0, $"Every card in the room belongs to this level's catalog ({strangers.Count} do not)" +
                                        (strangers.Count == 0 ? "" : ": " + string.Join(" | ", strangers.Take(30))));
            Check(inactive.Count == 0, $"No collection card is switched off in the scene ({inactive.Count})" +
                                       (inactive.Count == 0 ? "" : ": " + string.Join(" | ", inactive.Take(30))));
            Note("INFO", $"Cards of sets outside the collection (final card): {(finalSetCards.Count == 0 ? "none" : string.Join(" | ", finalSetCards))}");

            int badSets = 0;
            int roomCards = 0;
            int filed = 0;
            foreach (CardSetDefinition set in counting)
            {
                var missing = new List<int>();
                var triples = new List<int>();
                int duplicates = 0;
                for (int n = 1; n <= set.CardCount; n++)
                {
                    var key = new CardRef(set.SetId, n);
                    int k = copies.TryGetValue(key, out List<Card> list) ? list.Count : 0;
                    roomCards += k;
                    if (album.Contains(key))
                    {
                        k++;
                        filed++;
                    }

                    if (k == 0)
                        missing.Add(n);
                    else
                        duplicates += k - 1;

                    if (k > 2)
                        triples.Add(n);
                }

                bool ok = missing.Count == 0 && triples.Count == 0 && duplicates == set.DuplicateCount;
                if (!ok)
                {
                    badSets++;
                    Check(false, $"Set {set.SetId} ('{set.SetName}', {set.CardCount} cards): missing [{string.Join(",", missing)}], " +
                                 $"duplicates {duplicates} vs quota {set.DuplicateCount}, 3+ copies of [{string.Join(",", triples)}]");
                }

                if (set.CardCount % 10 != 0)
                    Observe(false, $"Set {set.SetId} has {set.CardCount} cards (not a multiple of 10)");

                if (set.Icon == null || set.BackTexture == null)
                    Observe(false, $"Set {set.SetId}: icon {(set.Icon != null)}, back {(set.BackTexture != null)}");
            }

            int expectedTotal = counting.Sum(s => s.CardCount + s.DuplicateCount);
            Check(badSets == 0, $"All {counting.Count} collection sets are complete, with exactly their duplicate quota ({badSets} not)");
            Check(roomCards + filed == expectedTotal, $"Cards in the room {roomCards} + filed {filed} == catalog total {expectedTotal} (cards + quota)");
            if (stats != null)
                Check(stats.TotalCards == expectedTotal, $"The stats' total {stats.TotalCards} == {expectedTotal}");

            List<CardStackContainer> boxes = CardStackContainer.All.Where(b => b != null && b.gameObject.scene == scene).ToList();
            int capacity = boxes.Sum(b => b.Capacity);
            int quota = counting.Sum(s => s.DuplicateCount);
            Check(boxes.Count > 0 && capacity >= quota, $"Duplicate boxes: {boxes.Count}, capacity {capacity} >= every duplicate {quota}");
            int boxIds = boxes.Select(b => b.ContainerId).Distinct().Count();
            Check(boxIds == boxes.Count, $"Each duplicate box has its own save id ({string.Join(", ", boxes.Select(b => b.ContainerId))})");

            // ---- 2. Where the player can stand ------------------------------------------------------
            Vector3 start = cam.transform.position;
            Quaternion startRotation = cam.transform.rotation;
            var area = new Bounds(start, Vector3.one);
            foreach (Card card in all)
                area.Encapsulate(card.transform.position);
            foreach (CardStackContainer box in boxes)
                area.Encapsulate(box.transform.position);
            area.Expand(new Vector3(5f, 0f, 5f));

            WalkGrid grid = BuildWalkGrid(start, area, pan, out string gridInfo);
            Note("INFO", $"Level {level} walk grid: {gridInfo}");
            if (!Check(grid != null && grid.ReachedCount > 30, $"A walkable area was found around the start ({grid?.ReachedCount ?? 0} cells)"))
            {
                EndStep();
                yield break;
            }

            LookRange look = ReadLookRange(cam);
            Note("INFO", $"Camera tilt range {look.Min:0.#}..{look.Max:0.#} deg, vertical half view {look.HalfFov:0.#} deg (90% of it used), eye height {grid.EyeY:0.###}");

            // ---- 3. Can each card be seen and clicked from somewhere -------------------------------
            var entries = new List<SweepEntry>();
            foreach (KeyValuePair<CardRef, List<Card>> pair in copies)
            {
                foreach (Card card in pair.Value)
                {
                    if (card == null || card.IsHeld || CardStackContainer.IsStored(card))
                        continue;

                    entries.Add(new SweepEntry { Card = card, Ref = pair.Key, Position = card.transform.position });
                }
            }

            int pickMask = GameLayers.WorldPick;
            int done = 0;
            LookRange pad = look;
            pad.HalfFov = 1f;
            foreach (SweepEntry entry in entries)
            {
                EvaluateReach(entry, grid, look, pickMask);

                // On a pad the aim is the middle of the screen, so the tilt itself has to reach the card.
                if (entry.Reachable)
                {
                    float pitch = PitchTo(entry.Eye, entry.Point);
                    entry.PadReachable = pitch >= pad.Min - pad.HalfFov && pitch <= pad.Max + pad.HalfFov;
                    if (!entry.PadReachable)
                    {
                        var padEntry = new SweepEntry { Card = entry.Card, Ref = entry.Ref, Position = entry.Position };
                        EvaluateReach(padEntry, grid, pad, pickMask);
                        entry.PadReachable = padEntry.Reachable;
                    }
                }

                if (++done % 120 == 0)
                    yield return null;
            }

            List<SweepEntry> unreachable = entries.Where(e => !e.Reachable).ToList();
            Check(unreachable.Count == 0, $"Level {level}: {entries.Count - unreachable.Count} of {entries.Count} floor cards can be seen and clicked from a walkable spot");
            List<SweepEntry> padOnly = entries.Where(e => e.Reachable && !e.PadReachable).ToList();
            Check(padOnly.Count == 0, $"Level {level}: every card the mouse can reach can also be put under the pad's crosshair ({padOnly.Count} cannot)");
            foreach (SweepEntry e in padOnly.Take(40))
                Note("FAIL", $"Pad cannot aim at {e.Ref} at {F(e.Position)}: from {F(e.Eye)} it needs a tilt of {PitchTo(e.Eye, e.Point):0.#} deg (allowed {look.Min:0.#}..{look.Max:0.#})");
            foreach (SweepEntry e in unreachable.Take(60))
            {
                Note("FAIL", $"Unreachable {e.Ref} at {F(e.Position)}: {e.Viewpoints} viewpoints tried ({e.PitchRejected} too steep), " +
                             $"blocked by {e.Blocker ?? "(no viewpoint)"}" +
                             (e.HasNearestEye ? $", nearest walkable eye {F(e.NearestEye)} ({Vector3.Distance(e.NearestEye, e.Position):0.00} m)" : ""));
            }

            int shots = 0;
            foreach (SweepEntry e in unreachable)
            {
                if (shots >= 12)
                    break;

                Vector3 eye = e.HasNearestEye ? e.NearestEye : start;
                ShootFrom($"unreachable_L{level}_{e.Ref.ToString().Replace('#', '_')}", eye, e.Position);
                shots++;
                yield return null;
            }

            WriteSweepCsv(level, entries);

            // ---- 4. The duplicate boxes can be aimed at --------------------------------------------
            foreach (CardStackContainer box in boxes)
                CheckBoxReach(box, grid, pickMask);

            // ---- 5. A sample picked up with a real click -------------------------------------------
            yield return RealPickupSample(level, entries.Where(e => e.Reachable && e.Direct).ToList(), look, hand, cam);

            // Back where the room put the player.
            cam.transform.position = start;
            object heading = Resolve<ICameraHeading>();
            if (heading != null)
            {
                Vector3 e2 = startRotation.eulerAngles;
                TryCall(heading, "SetPose", e2.y, Mathf.DeltaAngle(0f, e2.x));
            }

            EndStep();
        }

        private static bool TryCall(object target, string method, params object[] args)
        {
            try
            {
                Call(target, method, args);
                return true;
            }
            catch (Exception e)
            {
                Note("INFO", $"({target?.GetType().Name}.{method} failed: {e.GetType().Name}: {e.Message})");
                return false;
            }
        }

        private static LookRange ReadLookRange(Camera cam)
        {
            var range = new LookRange { Min = -85f, Max = 85f, HalfFov = cam.fieldOfView * 0.5f * 0.9f };
            object look = Resolve<ICameraHeading>();
            if (look == null)
                return range;

            float authored = GetOr(look, "_authoredPitch", 0f);
            object settings = GetOr<object>(look, "_settings", null);
            bool free = settings == null || GetOr(settings, "FreeLook", true);
            float up = settings == null ? 30f : GetOr(settings, "LookUpRange", 30f);
            float down = settings == null ? 15f : GetOr(settings, "LookDownRange", 15f);

            if (free)
            {
                range.Min = Mathf.Max(authored - up, -85f);
                range.Max = Mathf.Min(authored + down, 85f);
            }
            else
            {
                range.Min = authored;
                range.Max = authored;
            }

            Note("INFO", $"Look: authored tilt {authored:0.#}, free look {free}, up {up:0.#}, down {down:0.#}");
            return range;
        }

        // =========================================================================================
        // Walkable grid at eye height
        // =========================================================================================

        private sealed class WalkGrid
        {
            public Vector3 Origin;
            public float Cell;
            public int W;
            public int H;
            public float EyeY;
            public bool[] Free;
            public bool[] Reached;
            public int ReachedCount;

            public Vector3 Pos(int index) => new Vector3(Origin.x + (index % W) * Cell, EyeY, Origin.z + (index / W) * Cell);

            public void CellOf(Vector3 p, out int x, out int z)
            {
                x = Mathf.RoundToInt((p.x - Origin.x) / Cell);
                z = Mathf.RoundToInt((p.z - Origin.z) / Cell);
            }
        }

        /// <summary>
        /// The spots the camera can walk to: a grid at the camera's own height (it never changes
        /// height), each cell free where the camera's collision sphere fits, flooded from the start
        /// through moves the sphere can sweep - the same sweep the camera's own mover makes.
        /// </summary>
        private static WalkGrid BuildWalkGrid(Vector3 start, Bounds area, CameraPanSettings pan, out string info)
        {
            float radius = Mathf.Max(0.01f, pan.CollisionRadius);
            int mask = pan.CollisionMask.value;
            float cell = 0.15f;

            // Never more than 40 m from the start: a stray card far outside the room must not drag
            // the grid away from where the player actually is.
            float minX = Mathf.Max(area.min.x, start.x - 40f), maxX = Mathf.Min(area.max.x, start.x + 40f);
            float minZ = Mathf.Max(area.min.z, start.z - 40f), maxZ = Mathf.Min(area.max.z, start.z + 40f);
            float sizeX = Mathf.Max(1f, maxX - minX);
            float sizeZ = Mathf.Max(1f, maxZ - minZ);
            while ((sizeX / cell) * (sizeZ / cell) > 300000f)
                cell *= 1.25f;

            var grid = new WalkGrid
            {
                Cell = cell,
                EyeY = start.y,
                W = Mathf.CeilToInt(sizeX / cell) + 1,
                H = Mathf.CeilToInt(sizeZ / cell) + 1,
            };
            grid.Origin = new Vector3(minX, start.y, minZ);
            int count = grid.W * grid.H;
            grid.Free = new bool[count];
            grid.Reached = new bool[count];

            int free = 0;
            for (int i = 0; i < count; i++)
            {
                grid.Free[i] = !Physics.CheckSphere(grid.Pos(i), radius, mask, QueryTriggerInteraction.Ignore);
                if (grid.Free[i])
                    free++;
            }

            // The start cell: the nearest free one (the camera may sit a hair inside its skin width).
            grid.CellOf(start, out int sx, out int sz);
            int startIndex = -1;
            float best = float.MaxValue;
            for (int dz = -7; dz <= 7; dz++)
            {
                for (int dx = -7; dx <= 7; dx++)
                {
                    int x = sx + dx, z = sz + dz;
                    if (x < 0 || z < 0 || x >= grid.W || z >= grid.H)
                        continue;
                    int i = z * grid.W + x;
                    float d = (grid.Pos(i) - start).sqrMagnitude;
                    if (grid.Free[i] && d < best)
                    {
                        best = d;
                        startIndex = i;
                    }
                }
            }

            if (startIndex < 0)
            {
                info = $"{grid.W}x{grid.H} cells of {cell:0.###} m, {free} free, NO free cell within 1 m of the camera {F(start)}";
                return grid;
            }

            var queue = new Queue<int>();
            queue.Enqueue(startIndex);
            grid.Reached[startIndex] = true;
            grid.ReachedCount = 1;
            int[] ox = { 1, -1, 0, 0, 1, 1, -1, -1 };
            int[] oz = { 0, 0, 1, -1, 1, -1, 1, -1 };

            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                int x = i % grid.W, z = i / grid.W;
                Vector3 p = grid.Pos(i);
                for (int k = 0; k < 8; k++)
                {
                    int nx = x + ox[k], nz = z + oz[k];
                    if (nx < 0 || nz < 0 || nx >= grid.W || nz >= grid.H)
                        continue;
                    int n = nz * grid.W + nx;
                    if (grid.Reached[n] || !grid.Free[n])
                        continue;
                    if (Physics.CheckCapsule(p, grid.Pos(n), radius * 0.98f, mask, QueryTriggerInteraction.Ignore))
                        continue;
                    grid.Reached[n] = true;
                    grid.ReachedCount++;
                    queue.Enqueue(n);
                }
            }

            info = $"{grid.W}x{grid.H} cells of {cell:0.###} m over {F(area.min)}..{F(area.max)}, {free} free, {grid.ReachedCount} walkable " +
                   $"(~{grid.ReachedCount * cell * cell:0.#} m²), sphere {radius:0.###} m, mask {mask}";
            return grid;
        }

        // =========================================================================================
        // Reach of one card
        // =========================================================================================

        private static readonly float[] RingEdges = { 0f, 1f, 2f, 4f, 7f, 15f };
        private const int Sectors = 16;
        private static readonly RaycastHit[] SweepHits = new RaycastHit[48];
        private static readonly IComparer<RaycastHit> ByDistance = Comparer<RaycastHit>.Create((a, b) => a.distance.CompareTo(b.distance));

        private static void EvaluateReach(SweepEntry entry, WalkGrid grid, LookRange look, int pickMask)
        {
            Card card = entry.Card;
            var box = card.GetComponent<BoxCollider>();
            if (box == null || !box.enabled)
            {
                entry.Blocker = "(the card has no enabled collider)";
                return;
            }

            if ((pickMask & (1 << card.gameObject.layer)) == 0)
            {
                entry.Blocker = $"(the card is on layer '{LayerMask.LayerToName(card.gameObject.layer)}', which a pick ray ignores)";
                return;
            }

            List<Vector3> points = TargetPoints(card, box);
            var blockers = new Dictionary<string, int>();

            // Near rings first; the farthest ring only when nothing nearer works.
            foreach (float maxRadius in new[] { 7f, 15f })
            {
                List<int> views = Viewpoints(grid, entry.Position, maxRadius, maxRadius > 7f ? 7f : 0f, entry);
                foreach (int index in views)
                {
                    Vector3 eye = grid.Pos(index);
                    entry.Viewpoints++;

                    float pitch = PitchTo(eye, entry.Position);
                    if (pitch < look.Min - look.HalfFov || pitch > look.Max + look.HalfFov)
                    {
                        entry.PitchRejected++;
                        continue;
                    }

                    foreach (Vector3 point in points)
                    {
                        if (RayReaches(eye, point, card, pickMask, out bool direct, out string blocker))
                        {
                            entry.Reachable = true;
                            entry.Direct = direct;
                            entry.Eye = eye;
                            entry.Point = point;
                            entry.EyeDistance = Vector3.Distance(eye, point);
                            return;
                        }

                        if (blocker != null)
                        {
                            blockers.TryGetValue(blocker, out int c);
                            blockers[blocker] = c + 1;
                        }
                    }
                }
            }

            entry.Blocker = blockers.Count == 0
                ? null
                : string.Join("; ", blockers.OrderByDescending(kv => kv.Value).Take(3).Select(kv => $"{kv.Key} x{kv.Value}"));
        }

        /// <summary>The camera tilt that looks from the eye straight at the point (down is positive).</summary>
        private static float PitchTo(Vector3 eye, Vector3 point)
        {
            Vector3 d = point - eye;
            return Mathf.Asin(Mathf.Clamp(-d.y / Mathf.Max(0.0001f, d.magnitude), -1f, 1f)) * Mathf.Rad2Deg;
        }

        /// <summary>The middle of the card's face and four points around it, in the world.</summary>
        private static List<Vector3> TargetPoints(Card card, BoxCollider box)
        {
            Vector3 size = box.size;
            int thin = size.x <= size.y && size.x <= size.z ? 0 : size.y <= size.z ? 1 : 2;
            int a = thin == 0 ? 1 : 0;
            int b = thin == 2 ? 1 : 2;

            var points = new List<Vector3> { card.transform.TransformPoint(box.center) };
            foreach (float sa in new[] { -0.3f, 0.3f })
            {
                foreach (float sb in new[] { -0.3f, 0.3f })
                {
                    Vector3 local = box.center;
                    local[a] += size[a] * sa;
                    local[b] += size[b] * sb;
                    points.Add(card.transform.TransformPoint(local));
                }
            }

            return points;
        }

        /// <summary>
        /// Walkable cells around a card, the nearest per ring and per compass sector, nearest ring
        /// first - many directions and distances without trying every cell.
        /// </summary>
        private static List<int> Viewpoints(WalkGrid g, Vector3 target, float maxRadius, float minRadius, SweepEntry entry)
        {
            int rings = RingEdges.Length - 1;
            var best = new int[rings * Sectors];
            var bestD = new float[rings * Sectors];
            for (int i = 0; i < best.Length; i++)
            {
                best[i] = -1;
                bestD[i] = float.MaxValue;
            }

            g.CellOf(target, out int cx, out int cz);
            int r = Mathf.CeilToInt(maxRadius / g.Cell) + 1;
            float nearest = float.MaxValue;

            for (int z = Mathf.Max(0, cz - r); z <= Mathf.Min(g.H - 1, cz + r); z++)
            {
                for (int x = Mathf.Max(0, cx - r); x <= Mathf.Min(g.W - 1, cx + r); x++)
                {
                    int i = z * g.W + x;
                    if (!g.Reached[i])
                        continue;

                    float dx = g.Origin.x + x * g.Cell - target.x;
                    float dz = g.Origin.z + z * g.Cell - target.z;
                    float d = Mathf.Sqrt(dx * dx + dz * dz);

                    if (d < nearest)
                    {
                        nearest = d;
                        entry.NearestEye = g.Pos(i);
                        entry.HasNearestEye = true;
                    }

                    if (d > maxRadius || d < minRadius)
                        continue;

                    int ring = 0;
                    while (ring < rings - 1 && d >= RingEdges[ring + 1])
                        ring++;

                    int sector = (int)((Mathf.Atan2(dz, dx) + Mathf.PI) / (2f * Mathf.PI) * Sectors) % Sectors;
                    int bin = ring * Sectors + sector;
                    if (d < bestD[bin])
                    {
                        bestD[bin] = d;
                        best[bin] = i;
                    }
                }
            }

            var result = new List<int>();
            for (int bin = 0; bin < best.Length; bin++)
            {
                if (best[bin] >= 0)
                    result.Add(best[bin]);
            }

            return result;
        }

        /// <summary>
        /// Whether a pick ray from the eye reaches this card: the same layers and triggers the game's
        /// own ray sees, with other cards let through (they can be picked up first).
        /// </summary>
        private static bool RayReaches(Vector3 eye, Vector3 point, Card card, int mask, out bool direct, out string blocker)
        {
            direct = true;
            blocker = null;

            Vector3 d = point - eye;
            float dist = d.magnitude;
            if (dist < 0.05f)
            {
                blocker = "(eye inside the card)";
                return false;
            }

            if (dist > 49.5f)
            {
                blocker = "(farther than the 50 m pick range)";
                return false;
            }

            int n = Physics.RaycastNonAlloc(eye, d / dist, SweepHits, dist + 0.03f, mask, QueryTriggerInteraction.Collide);
            Array.Sort(SweepHits, 0, n, ByDistance);

            for (int i = 0; i < n; i++)
            {
                Collider hit = SweepHits[i].collider;
                if (hit == null)
                    continue;

                Card owner = hit.GetComponentInParent<Card>();
                if (owner == card)
                    return true;

                if (owner != null)
                {
                    direct = false;
                    continue;
                }

                blocker = DescribeCollider(hit);
                return false;
            }

            blocker = "(the ray missed the card)";
            return false;
        }

        private static string DescribeCollider(Collider c) =>
            c == null ? "(none)" : $"{PathOf(c.transform)}{(c.isTrigger ? " (trigger)" : "")} [{LayerMask.LayerToName(c.gameObject.layer)}]";

        private static void CheckBoxReach(CardStackContainer box, WalkGrid grid, int pickMask)
        {
            float reach = GetOr(box, "interactionDistance", 2f);
            Bounds bounds = new Bounds(box.transform.position, Vector3.zero);
            foreach (Renderer r in box.GetComponentsInChildren<Renderer>())
            {
                if (r.GetComponentInParent<Card>() == null)
                    bounds.Encapsulate(r.bounds);
            }

            Vector3 top = new Vector3(bounds.center.x, bounds.max.y, bounds.center.z);
            float bestDistance = float.MaxValue;
            string why = "no walkable spot within reach";

            for (int i = 0; i < grid.Reached.Length; i++)
            {
                if (!grid.Reached[i])
                    continue;

                Vector3 eye = grid.Pos(i);
                float d = Vector3.Distance(eye, top);
                if (d > reach - 0.05f || d >= bestDistance)
                    continue;

                Vector3 dir = (top - eye) / d;
                int n = Physics.RaycastNonAlloc(eye, dir, SweepHits, Mathf.Max(0f, d - 0.03f), pickMask, QueryTriggerInteraction.Ignore);
                bool blocked = false;
                for (int k = 0; k < n && !blocked; k++)
                {
                    Collider hit = SweepHits[k].collider;
                    if (hit != null && hit.GetComponentInParent<CardStackContainer>() != box && hit.GetComponentInParent<Card>() == null)
                    {
                        blocked = true;
                        why = "blocked by " + DescribeCollider(hit);
                    }
                }

                if (!blocked)
                    bestDistance = d;
            }

            Check(bestDistance < float.MaxValue,
                $"Duplicate box '{box.ContainerId}' at {F(top)} can be aimed at from {(bestDistance < float.MaxValue ? $"{bestDistance:0.00} m" : why)} (reach {reach:0.0} m)");
        }

        private static void WriteSweepCsv(int level, List<SweepEntry> entries)
        {
            var sb = new StringBuilder("card;x;y;z;reachable;pad;direct;eye_x;eye_y;eye_z;distance;viewpoints;too_steep;blocker\n");
            foreach (SweepEntry e in entries)
            {
                sb.Append(e.Ref).Append(';')
                    .Append(e.Position.x.ToString("0.###", CultureInfo.InvariantCulture)).Append(';')
                    .Append(e.Position.y.ToString("0.###", CultureInfo.InvariantCulture)).Append(';')
                    .Append(e.Position.z.ToString("0.###", CultureInfo.InvariantCulture)).Append(';')
                    .Append(e.Reachable).Append(';').Append(e.PadReachable).Append(';').Append(e.Direct).Append(';')
                    .Append(e.Eye.x.ToString("0.##", CultureInfo.InvariantCulture)).Append(';')
                    .Append(e.Eye.y.ToString("0.##", CultureInfo.InvariantCulture)).Append(';')
                    .Append(e.Eye.z.ToString("0.##", CultureInfo.InvariantCulture)).Append(';')
                    .Append(e.EyeDistance.ToString("0.##", CultureInfo.InvariantCulture)).Append(';')
                    .Append(e.Viewpoints).Append(';').Append(e.PitchRejected).Append(';')
                    .Append((e.Blocker ?? string.Empty).Replace(';', ',')).Append('\n');
            }

            try
            {
                File.WriteAllText(Path.Combine(OutDir, $"sweep_level{level}.csv"), sb.ToString(), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Note("INFO", "(could not write the sweep csv: " + ex.Message + ")");
            }
        }

        // =========================================================================================
        // Real clicks
        // =========================================================================================

        private static IEnumerator RealPickupSample(int level, List<SweepEntry> candidates, LookRange look, CardHand hand, Camera cam)
        {
            IInputActions input = Resolve<IInputActions>();
            InputAction interact = input?.Find(GameInputActions.Interact);
            string paths = interact == null ? "(no action)" : string.Join(", ", interact.bindings.Select(b => b.effectivePath));
            Note("INFO", $"Interact is bound to: {paths}");
            if (interact == null || paths.IndexOf("<Mouse>/leftButton", StringComparison.OrdinalIgnoreCase) < 0)
            {
                Observe(false, "Interact is not on the left mouse button in this profile; the real-click sample is skipped");
                yield break;
            }

            object heading = Resolve<ICameraHeading>();
            if (heading == null || candidates.Count == 0)
            {
                Observe(false, $"Real-click sample skipped (camera heading {heading != null}, candidates {candidates.Count})");
                yield break;
            }

            // The hard ones (far, steep) and a spread of the rest.
            var rng = new System.Random(4099 + level);
            var sample = new List<SweepEntry>();
            sample.AddRange(candidates.OrderByDescending(e => e.EyeDistance).Take(6));
            sample.AddRange(candidates.OrderByDescending(e => Mathf.Abs(e.Eye.y - e.Point.y) / Mathf.Max(0.01f, e.EyeDistance)).Take(5));
            foreach (SweepEntry e in candidates.OrderBy(_ => rng.Next()))
            {
                if (sample.Count >= 24)
                    break;
                if (!sample.Contains(e))
                    sample.Add(e);
            }

            sample = sample.Distinct().ToList();

            int fired = 0;
            Action<InputAction.CallbackContext> onPerformed = _ => fired++;
            interact.performed += onPerformed;

            int attempted = 0, picked = 0, noInput = 0;
            try
            {
                TestMouse();
                yield return Frames(2);

                foreach (SweepEntry e in sample)
                {
                    if (e.Card == null || e.Card.IsHeld)
                        continue;

                    EmptyHand(hand);
                    yield return Frames(1);

                    cam.transform.position = e.Eye;
                    Vector3 d = e.Point - e.Eye;
                    float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
                    float pitch = Mathf.Asin(Mathf.Clamp(-d.normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
                    pitch = Mathf.Clamp(pitch, look.Min, look.Max);
                    TryCall(heading, "SetPose", yaw, pitch);
                    yield return Frames(2);

                    Vector3 sp = cam.WorldToScreenPoint(e.Point);
                    if (sp.z <= 0f || !cam.pixelRect.Contains(sp))
                    {
                        Check(false, $"Real click {e.Ref}: the card is not on screen from {F(e.Eye)} (screen {sp.x:0},{sp.y:0}, rect {cam.pixelRect})");
                        continue;
                    }

                    Ray ray = cam.ScreenPointToRay(sp);
                    bool any = Physics.Raycast(ray, out RaycastHit hit, 50f, GameLayers.WorldPick, QueryTriggerInteraction.Collide);
                    string first = any ? DescribeCollider(hit.collider) : "(nothing)";

                    QueueMouse(sp, false);
                    yield return Frames(2);
                    bool overUi = AimPoint.IsOverUi();
                    int before = fired;

                    QueueMouse(sp, true);
                    yield return Frames(2);
                    QueueMouse(sp, false);
                    yield return Frames(3);

                    attempted++;
                    bool arrived = fired > before;
                    bool held = e.Card != null && e.Card.IsHeld;
                    if (held)
                    {
                        picked++;
                        continue;
                    }

                    if (!arrived)
                    {
                        noInput++;
                        Note("INFO", $"Real click {e.Ref}: the click never reached Interact (pointer over UI {overUi}, scheme {ActiveInputScheme.Current})");
                        if (picked == 0 && noInput >= 3)
                            break;
                        continue;
                    }

                    Check(false, $"Real click {e.Ref} from {F(e.Eye)}: not picked up. The game's ray hits {first}; pointer over UI {overUi}" +
                                 $"{(overUi ? " (" + UiUnder(sp) + ")" : "")}; room live {WorldInteractionLock.RoomIsLive}; hand {hand.Cards.Count}/{hand.SlotCount}; " +
                                 $"scheme {ActiveInputScheme.Current}");
                    yield return null;
                    ShootNow($"click_failed_L{level}_{e.Ref.ToString().Replace('#', '_')}", 1280, 800, cam, true);
                }
            }
            finally
            {
                interact.performed -= onPerformed;
            }

            EmptyHand(hand);

            if (picked == 0 && noInput > 0)
            {
                Observe(false, $"Level {level}: simulated clicks never reached the game in batchmode ({noInput} tries) - real pickups not verified here");
                yield break;
            }

            Check(attempted > 0 && picked == attempted - noInput,
                $"Level {level}: {picked} of {attempted} cards picked up with a real click ({noInput} clicks lost before the game saw them)");
        }

        private static void EmptyHand(CardHand hand)
        {
            foreach (Card held in hand.Cards.ToList())
            {
                if (held == null)
                    continue;

                hand.TryRemove(held);
                Object.Destroy(held.gameObject);
            }
        }

        private static string UiUnder(Vector2 screen)
        {
            var system = UnityEngine.EventSystems.EventSystem.current;
            if (system == null)
                return "no event system";

            var results = new List<UnityEngine.EventSystems.RaycastResult>();
            system.RaycastAll(new UnityEngine.EventSystems.PointerEventData(system) { position = screen }, results);
            return results.Count == 0 ? "nothing" : string.Join(", ", results.Take(3).Select(r => PathOf(r.gameObject.transform)));
        }
    }
}
