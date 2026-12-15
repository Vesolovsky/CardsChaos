using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using CardsChaos.Cards;
using CardsChaos.Cards.Album;
using UnityEngine;
using UnityEngine.SceneManagement;
using Vesolovsky.Core.Services;
using Vesolovsky.Game.Services.Save;
using Vesolovsky.Game.Utils;
using Object = UnityEngine.Object;

namespace ClaudeRegression
{
    /// <summary>
    /// place2: new spots for the level 2 cards that lie higher than the player's eye (on the dining
    /// table), where nobody can see them. For each it tries points on rings around the card, nearest
    /// first, and keeps the first where the card lies flat on the floor or a rug, wholly supported,
    /// clear of furniture and other cards by 1.5 cm, with nothing over it, and wholly in view of a
    /// walkable spot at a tilt the pad's crosshair can take. Only when no such spot is found does a
    /// second pass allow a spot with something over it (under the table). Nothing is saved: the cards
    /// go back where they were. Shots are taken without the fog of war, with a JPEG copy in share\.
    /// sweep2: the sweep of level 2 alone.
    /// </summary>
    public static partial class ClaudeReg
    {
        private static readonly float[] PlaceRadii = { 0.25f, 0.35f, 0.45f, 0.55f, 0.7f, 0.85f, 1.0f, 1.2f, 1.5f };

        private static IEnumerator PlaceSession()
        {
            yield return BootStep("1");
            yield return Guarded(() => NewGameStep("2", "place.slot"), "2", "New Game in an empty slot (Classic)");
            yield return Guarded(() => TravelDirect("3", GameLevels.Second), "3", "Straight to level 2");
            yield return Guarded(() => SuggestSpots("4", GameLevels.Second), "4", "Level 2: new spots for the cards above eye height");
        }

        private static IEnumerator Sweep2Session()
        {
            yield return BootStep("1");
            yield return Guarded(() => NewGameStep("2", "sweep.slot"), "2", "New Game in an empty slot (Classic)");
            yield return Guarded(() => TravelDirect("3", GameLevels.Second), "3", "Straight to level 2");
            yield return Guarded(() => SweepRoom("4", GameLevels.Second), "4", "Level 2: every card present, reachable and pickable");
        }

        private sealed class PlaceSpot
        {
            public Vector3 Position;
            public string Surface;
            public Vector3 Eye;
            public float Radius;
            public bool Open;
        }

        private static IEnumerator SuggestSpots(string id, int level)
        {
            BeginStep(id, $"Level {level}: new spots for the cards above eye height");
            yield return DismissLetters();
            yield return Wait(() => WorldInteractionLock.RoomIsLive, 30, "room live", quiet: true);
            yield return Sleep(2f);

            Camera cam = MainCamera();
            CameraPanSettings pan = Resolve<CameraPanSettings>();
            if (!Check(cam != null && pan != null, "Camera and pan settings found"))
            {
                EndStep();
                yield break;
            }

            Scene scene = SceneManager.GetActiveScene();
            List<Card> all = FindAll<Card>()
                .Where(c => c.gameObject.scene == scene && c.gameObject.activeInHierarchy && !c.IsHeld && !CardStackContainer.IsStored(c))
                .ToList();

            Vector3 start = cam.transform.position;
            var area = new Bounds(start, Vector3.one);
            foreach (Card card in all)
                area.Encapsulate(card.transform.position);
            area.Expand(new Vector3(5f, 0f, 5f));

            WalkGrid grid = BuildWalkGrid(start, area, pan, out string gridInfo);
            Note("INFO", $"Level {level} walk grid: {gridInfo}");
            if (!Check(grid != null && grid.ReachedCount > 30, $"A walkable area was found ({grid?.ReachedCount ?? 0} cells)"))
            {
                EndStep();
                yield break;
            }

            LookRange look = ReadLookRange(cam);
            LookRange pad = look;
            pad.HalfFov = 1f;
            int pickMask = GameLayers.WorldPick;

            // A card lying flat sits half its thickness above what it lies on: the room's own cards
            // straight on the floor do (-0.6739455 over a collider top of -0.6756957 in level 2).
            // The median read off the room's floor cards is logged beside it: stacks raise it.
            float offset = HalfThickness(all);
            Note("INFO", $"A flat card sits {offset * 1000f:0.00} mm above what it lies on (median of the room's floor cards: " +
                         $"{FloorCardOffset(all, grid.EyeY) * 1000f:0.00} mm)");

            List<Card> targets = all.Where(c => c.transform.position.y > grid.EyeY - 0.05f).ToList();
            Note("INFO", $"{targets.Count} card(s) at or above eye height (eye y {grid.EyeY:0.###}): " +
                         string.Join(", ", targets.Select(c => $"{c.name} at {F(c.transform.position)}")));

            List<Bounds> furniture = FurnitureBounds(targets, 4f);
            Note("INFO", $"{furniture.Count} furniture shape(s) near them");

            var moved = new List<KeyValuePair<Transform, Pose>>();
            var placedCards = new List<Card>();
            foreach (Card card in targets)
            {
                var box = card.GetComponent<BoxCollider>();
                CardIdentity identity = card.GetComponent<CardIdentity>();
                var cardRef = identity != null ? new CardRef(identity.SetId, identity.Number) : default;
                var before = new SweepEntry { Card = card, Ref = cardRef, Position = card.transform.position };
                EvaluateReach(before, grid, look, pickMask);
                bool padBefore = PadReaches(before, grid, look, pad, pickMask);
                Note("INFO", $"{card.name} at {F(card.transform.position)}: mouse {before.Reachable}, pad {padBefore}" +
                             (before.Reachable ? "" : $", blocked by {before.Blocker ?? "(no viewpoint)"}"));
                if (!Check(box != null, $"{card.name} has a box collider"))
                    continue;

                Note("INFO", $"{card.name}: its face is {FaceTilt(card, box):0.#} deg off flat");

                Transform t = card.transform;
                var original = new Pose(t.position, t.rotation);
                moved.Add(new KeyValuePair<Transform, Pose>(t, original));

                PlaceSpot spot = null;
                int tried = 0;
                var rejects = new Dictionary<string, int>();
                foreach (bool wantOpen in new[] { true, false })
                {
                    foreach (float radius in PlaceRadii)
                    {
                        for (int step = 0; step < 24 && spot == null; step++)
                        {
                            tried++;
                            float angle = (step * 15f + radius * 40f) * Mathf.Deg2Rad;
                            Vector3 p = original.position + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
                            if (!SurfaceBelow(p, grid.EyeY, out RaycastHit surface, out string why))
                            {
                                TallyReject(rejects, why);
                                continue;
                            }

                            t.SetPositionAndRotation(new Vector3(p.x, surface.point.y + offset, p.z), original.rotation);
                            Physics.SyncTransforms();
                            if (!Supported(card, box, surface.point.y))
                            {
                                TallyReject(rejects, "not flat under the whole card");
                                continue;
                            }

                            if (TouchesSomething(card, box, surface.collider, surface.point.y, out string what))
                            {
                                TallyReject(rejects, "touches " + what);
                                continue;
                            }

                            bool open = OpenAbove(card, box, furniture);
                            if (wantOpen && !open)
                            {
                                TallyReject(rejects, "something over it");
                                continue;
                            }

                            if (!WhollyInView(card, box, grid, pad, pickMask, out Vector3 eye))
                            {
                                TallyReject(rejects, "not wholly in view at a pad's tilt");
                                continue;
                            }

                            spot = new PlaceSpot
                            {
                                Position = t.position,
                                Surface = DescribeCollider(surface.collider),
                                Eye = eye,
                                Radius = radius,
                                Open = open,
                            };
                        }

                        if (spot != null)
                            break;

                        yield return null;
                    }

                    if (spot != null)
                        break;
                }

                if (spot == null)
                {
                    t.SetPositionAndRotation(original.position, original.rotation);
                    Physics.SyncTransforms();
                    Check(false, $"{card.name}: no clear spot in view within {PlaceRadii[PlaceRadii.Length - 1]:0.0} m ({tried} tried: " +
                                 string.Join("; ", rejects.OrderByDescending(kv => kv.Value).Take(5).Select(kv => $"{kv.Key} x{kv.Value}")) + ")");
                    continue;
                }

                // Left at its new spot while the next card searches, so two cards never take the same one.
                t.SetPositionAndRotation(spot.Position, original.rotation);
                Physics.SyncTransforms();
                placedCards.Add(card);

                // The sweep's own checks, from the new spot.
                var after = new SweepEntry { Card = card, Ref = cardRef, Position = t.position };
                EvaluateReach(after, grid, look, pickMask);
                bool padAfter = PadReaches(after, grid, look, pad, pickMask);
                Check(after.Reachable && padAfter, $"{card.name}: from its new spot the mouse ({after.Reachable}) and the pad ({padAfter}) both reach it");

                Vector3 local = t.parent != null ? t.parent.InverseTransformPoint(t.position) : t.position;
                Note("PLACE", $"{card.name}: m_LocalPosition {{x: {R(local.x)}, y: {R(local.y)}, z: {R(local.z)}}} " +
                              $"on {spot.Surface}, {spot.Radius:0.00} m from where it was, {(spot.Open ? "nothing over it" : "UNDER something")}; " +
                              $"wholly in view from {F(spot.Eye)} ({Vector3.Distance(spot.Eye, spot.Position):0.00} m, tilt {PitchTo(spot.Eye, spot.Position):0.#} deg)");
                PlaceShot($"place_L{level}_{card.name}", spot.Eye, spot.Position);
                yield return null;
            }

            if (placedCards.Count > 0)
            {
                Vector3 mid = Vector3.zero;
                foreach (Card c in placedCards)
                    mid += c.transform.position;
                mid /= placedCards.Count;

                int overview = OverviewEye(grid, mid, placedCards, out int seen);
                if (overview >= 0)
                {
                    Note("INFO", $"Overview from {F(grid.Pos(overview))}: {seen} of {placedCards.Count} moved card(s) in view");
                    PlaceShot($"place_L{level}_overview", grid.Pos(overview), mid);
                }
            }

            foreach (KeyValuePair<Transform, Pose> m in moved)
            {
                if (m.Key != null)
                    m.Key.SetPositionAndRotation(m.Value.position, m.Value.rotation);
            }

            Physics.SyncTransforms();
            Check(placedCards.Count == targets.Count, $"Found a spot for {placedCards.Count} of {targets.Count} card(s)");
            EndStep();
        }

        private static string R(float v) => v.ToString("R", CultureInfo.InvariantCulture);

        private static void TallyReject(Dictionary<string, int> rejects, string why)
        {
            why = why ?? "?";
            rejects.TryGetValue(why, out int n);
            rejects[why] = n + 1;
        }

        private static int ThinAxis(Vector3 size) => size.x <= size.y && size.x <= size.z ? 0 : size.y <= size.z ? 1 : 2;

        /// <summary>The same pad test the sweep makes: the tilt to the point it was reached at, or another viewpoint inside the pad's range.</summary>
        private static bool PadReaches(SweepEntry entry, WalkGrid grid, LookRange look, LookRange pad, int pickMask)
        {
            if (!entry.Reachable)
                return false;

            float pitch = PitchTo(entry.Eye, entry.Point);
            if (pitch >= pad.Min - pad.HalfFov && pitch <= pad.Max + pad.HalfFov)
                return true;

            var padEntry = new SweepEntry { Card = entry.Card, Ref = entry.Ref, Position = entry.Position };
            EvaluateReach(padEntry, grid, pad, pickMask);
            return padEntry.Reachable;
        }

        /// <summary>A big flat collider named after the floor (not a floor lamp).</summary>
        private static bool IsFloor(Collider c)
        {
            if (c == null || c.name.IndexOf("Floor", StringComparison.OrdinalIgnoreCase) < 0)
                return false;

            Vector3 size = c.bounds.size;
            return size.x > 1.5f && size.z > 1.5f && size.y < 0.6f;
        }

        /// <summary>Whether something drawn is where the collider is (no invisible blocker).</summary>
        private static bool IsVisibleAt(Collider c, Vector3 point)
        {
            foreach (Renderer r in c.GetComponentsInChildren<Renderer>().Concat(c.GetComponentsInParent<Renderer>()))
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || r is ParticleSystemRenderer)
                    continue;

                Bounds b = r.bounds;
                b.Expand(0.04f);
                if (b.Contains(point))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// What a card could lie on straight below a point: the first solid thing going down from just
        /// under the eye, facing up, low enough to be seen from above, drawn, and not another card.
        /// </summary>
        private static bool SurfaceBelow(Vector3 p, float eyeY, out RaycastHit surface, out string why)
        {
            surface = default;
            why = null;
            var origin = new Vector3(p.x, eyeY - 0.05f, p.z);
            RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, 2f, ~0, QueryTriggerInteraction.Ignore);
            if (hits.Length == 0)
            {
                why = "nothing below";
                return false;
            }

            RaycastHit first = hits.OrderBy(h => h.distance).First();
            if (first.collider.GetComponentInParent<Card>() != null)
            {
                why = "on another card";
                return false;
            }

            if (first.normal.y < 0.98f)
            {
                why = "sloped surface";
                return false;
            }

            if (first.point.y > eyeY - 0.25f)
            {
                why = "surface too high to see";
                return false;
            }

            if (!IsFloor(first.collider) && !IsVisibleAt(first.collider, first.point))
            {
                why = "invisible surface " + first.collider.name;
                return false;
            }

            surface = first;
            return true;
        }

        /// <summary>Each corner of the card's face has the same surface under it (no overhang, no step).</summary>
        private static bool Supported(Card card, BoxCollider box, float surfaceY)
        {
            Vector3 size = box.size;
            int thin = ThinAxis(size);
            int a = thin == 0 ? 1 : 0;
            int b = thin == 2 ? 1 : 2;
            foreach (float sa in new[] { -0.5f, 0.5f })
            {
                foreach (float sb in new[] { -0.5f, 0.5f })
                {
                    Vector3 local = box.center;
                    local[a] += size[a] * sa;
                    local[b] += size[b] * sb;
                    Vector3 w = card.transform.TransformPoint(local);
                    RaycastHit[] hits = Physics.RaycastAll(new Vector3(w.x, surfaceY + 0.05f, w.z), Vector3.down, 0.1f, ~0, QueryTriggerInteraction.Ignore);
                    bool ok = false;
                    foreach (RaycastHit hit in hits.OrderBy(h => h.distance))
                    {
                        if (hit.collider.GetComponentInParent<Card>() != null)
                            continue;

                        ok = hit.normal.y > 0.95f && Mathf.Abs(hit.point.y - surfaceY) <= 0.002f;
                        break;
                    }

                    if (!ok)
                        return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Whether anything but the surface the card lies on comes within 1.5 cm of its edges, from just
        /// above that surface to 3 cm up: furniture, a rug's edge, another card.
        /// </summary>
        private static bool TouchesSomething(Card card, BoxCollider box, Collider support, float surfaceY, out string what)
        {
            what = null;
            Transform t = card.transform;
            Vector3 size = Vector3.Scale(box.size, t.lossyScale);
            size = new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z));
            Vector3 half = size * 0.5f + new Vector3(0.015f, 0.015f, 0.015f);
            half[ThinAxis(size)] = 0.015f;
            Vector3 center = t.TransformPoint(box.center);
            center.y = surfaceY + 0.0155f;
            Collider[] hits = Physics.OverlapBox(center, half, t.rotation, ~0, QueryTriggerInteraction.Ignore);
            foreach (Collider hit in hits)
            {
                if (hit == null || hit == box || hit == support || hit.transform.IsChildOf(t) || IsFloor(hit))
                    continue;

                what = DescribeCollider(hit);
                return true;
            }

            return false;
        }

        /// <summary>The shapes of things drawn near the cards: not cards, not the room's shell, not flat things like rugs.</summary>
        private static List<Bounds> FurnitureBounds(List<Card> near, float radius)
        {
            var list = new List<Bounds>();
            if (near.Count == 0)
                return list;

            foreach (Renderer r in FindAll<Renderer>())
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                    continue;

                if (r.GetComponentInParent<Card>() != null)
                    continue;

                Bounds b = r.bounds;
                if (b.size.x > 4f || b.size.z > 4f || b.size.y < 0.03f)
                    continue;

                bool close = near.Any(c =>
                {
                    Vector3 d = b.center - c.transform.position;
                    return new Vector2(d.x, d.z).magnitude < radius + new Vector2(b.extents.x, b.extents.z).magnitude;
                });
                if (close)
                    list.Add(b);
            }

            return list;
        }

        /// <summary>Nothing solid over the card up to 1.2 m, and no piece of furniture's shape around it (a table top, a chair).</summary>
        private static bool OpenAbove(Card card, BoxCollider box, List<Bounds> furniture)
        {
            Vector3 c = card.transform.TransformPoint(box.center);
            RaycastHit[] hits = Physics.RaycastAll(c + Vector3.up * 0.01f, Vector3.up, 1.2f, ~0, QueryTriggerInteraction.Ignore);
            if (hits.Any(h => h.collider.GetComponentInParent<Card>() == null))
                return false;

            Vector3 probe = c + Vector3.up * 0.03f;
            foreach (Bounds b in furniture)
            {
                if (b.Contains(probe))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// A walkable spot from which the whole face of the card is in sight and can be clicked, at a
        /// tilt the pad's crosshair can take: its middle, four points around it and its corners, each
        /// reached by a pick ray with nothing in front (not even another card) and by a sight ray.
        /// </summary>
        private static bool WhollyInView(Card card, BoxCollider box, WalkGrid grid, LookRange pad, int pickMask, out Vector3 eye)
        {
            eye = default;
            List<Vector3> points = TargetPoints(card, box);
            Vector3 size = box.size;
            int thin = ThinAxis(size);
            int a = thin == 0 ? 1 : 0;
            int b = thin == 2 ? 1 : 2;
            foreach (float sa in new[] { -0.42f, 0.42f })
            {
                foreach (float sb in new[] { -0.42f, 0.42f })
                {
                    Vector3 local = box.center;
                    local[a] += size[a] * sa;
                    local[b] += size[b] * sb;
                    points.Add(card.transform.TransformPoint(local));
                }
            }

            int held = LayerMask.NameToLayer("HeldCard");
            int sightMask = held >= 0 ? ~(1 << held) : ~0;
            var probe = new SweepEntry { Card = card, Position = card.transform.position };
            foreach (int index in Viewpoints(grid, probe.Position, 7f, 0f, probe))
            {
                Vector3 e = grid.Pos(index);
                float pitch = PitchTo(e, points[0]);
                if (pitch < pad.Min - pad.HalfFov || pitch > pad.Max + pad.HalfFov)
                    continue;

                bool all = true;
                foreach (Vector3 point in points)
                {
                    if (!RayReaches(e, point, card, pickMask, out bool direct, out _) || !direct || !SightReaches(e, point, card, sightMask))
                    {
                        all = false;
                        break;
                    }
                }

                if (all)
                {
                    eye = e;
                    return true;
                }
            }

            return false;
        }

        /// <summary>A sight line: the first solid thing (triggers ignored, any layer) on the way to the point is the card.</summary>
        private static bool SightReaches(Vector3 eye, Vector3 point, Card card, int mask)
        {
            Vector3 d = point - eye;
            float dist = d.magnitude;
            if (dist < 0.05f)
                return false;

            RaycastHit[] hits = Physics.RaycastAll(eye, d / dist, dist + 0.03f, mask, QueryTriggerInteraction.Ignore);
            foreach (RaycastHit hit in hits.OrderBy(h => h.distance))
            {
                if (hit.collider == null)
                    continue;

                return hit.collider.GetComponentInParent<Card>() == card;
            }

            return false;
        }

        /// <summary>A walkable spot 1.6-3.2 m from the point that has the most of the cards in sight, nearest 2.2 m first.</summary>
        private static int OverviewEye(WalkGrid grid, Vector3 mid, List<Card> cards, out int seen)
        {
            seen = 0;
            int best = -1;
            float bestScore = float.MaxValue;
            int held = LayerMask.NameToLayer("HeldCard");
            int sightMask = held >= 0 ? ~(1 << held) : ~0;
            for (int i = 0; i < grid.Reached.Length; i++)
            {
                if (!grid.Reached[i])
                    continue;

                Vector3 e = grid.Pos(i);
                float d = new Vector2(e.x - mid.x, e.z - mid.z).magnitude;
                if (d < 1.6f || d > 3.2f)
                    continue;

                int count = 0;
                foreach (Card c in cards)
                {
                    var box = c.GetComponent<BoxCollider>();
                    if (box != null && SightReaches(e, c.transform.TransformPoint(box.center), c, sightMask))
                        count++;
                }

                float score = Mathf.Abs(d - 2.2f);
                if (count > seen || (count == seen && score < bestScore))
                {
                    seen = count;
                    best = i;
                    bestScore = score;
                }
            }

            return best;
        }

        /// <summary>How far the card's face is from lying flat, in degrees.</summary>
        private static float FaceTilt(Card card, BoxCollider box)
        {
            Vector3 axis = Vector3.zero;
            axis[ThinAxis(box.size)] = 1f;
            float angle = Vector3.Angle(card.transform.TransformDirection(axis), Vector3.up);
            return angle > 90f ? 180f - angle : angle;
        }

        /// <summary>Half the thickness of a card's box collider, from the first card that has one.</summary>
        private static float HalfThickness(List<Card> cards)
        {
            foreach (Card card in cards)
            {
                var box = card.GetComponent<BoxCollider>();
                if (box == null)
                    continue;

                Vector3 size = Vector3.Scale(box.size, card.transform.lossyScale);
                size = new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z));
                return size[ThinAxis(size)] * 0.5f;
            }

            return 0.00175f;
        }

        /// <summary>The median height of a floor card above the floor right under it.</summary>
        private static float FloorCardOffset(List<Card> cards, float eyeY)
        {
            var offsets = new List<float>();
            foreach (Card card in cards.Where(c => c.transform.position.y < eyeY - 0.5f).Take(120))
            {
                Vector3 p = card.transform.position;
                RaycastHit[] hits = Physics.RaycastAll(p + Vector3.up * 0.05f, Vector3.down, 0.3f, ~0, QueryTriggerInteraction.Ignore);
                foreach (RaycastHit hit in hits.OrderBy(h => h.distance))
                {
                    if (hit.collider.GetComponentInParent<Card>() != null)
                        continue;

                    if (IsFloor(hit.collider))
                        offsets.Add(p.y - hit.point.y);
                    break;
                }
            }

            if (offsets.Count == 0)
                return 0.002f;

            offsets.Sort();
            return offsets[offsets.Count / 2];
        }

        /// <summary>
        /// The room from an eye, without the UI and without the fog of war (which greys what the player
        /// has not seen from where they stand, not from where this camera is), plus a JPEG copy in share\.
        /// A field of view above zero replaces the camera's for this shot only.
        /// </summary>
        private static void PlaceShot(string name, Vector3 eye, Vector3 lookAt, int width = 1280, int height = 800, float fov = -1f)
        {
            Camera main = MainCamera();
            if (main == null)
            {
                Note("INFO", $"(no camera for '{name}')");
                return;
            }

            Transform t = main.transform;
            Vector3 position = t.position;
            Quaternion rotation = t.rotation;
            float oldFov = main.fieldOfView;
            var fog = new List<KeyValuePair<FOW.FogOfWarPass, bool>>();
            try
            {
                foreach (FOW.FogOfWarPass pass in FogPasses())
                {
                    fog.Add(new KeyValuePair<FOW.FogOfWarPass, bool>(pass, pass.EffectEnabled));
                    pass.EffectEnabled = false;
                }

                t.position = eye;
                t.rotation = Quaternion.LookRotation(lookAt - eye, Vector3.up);
                if (fov > 0f)
                    main.fieldOfView = fov;
                ShareJpg(ShootNow(name, width, height, main, withUi: false));
            }
            catch (Exception e)
            {
                Note("INFO", $"(screenshot '{name}' failed: {e.GetType().Name}: {e.Message})");
            }
            finally
            {
                foreach (KeyValuePair<FOW.FogOfWarPass, bool> f in fog)
                    f.Key.EffectEnabled = f.Value;

                t.position = position;
                t.rotation = rotation;
                main.fieldOfView = oldFov;
            }
        }

        private static List<FOW.FogOfWarPass> FogPasses()
        {
            var passes = new List<FOW.FogOfWarPass>();
            if (FOW.FogOfWarPass.instance != null)
                passes.Add(FOW.FogOfWarPass.instance);

            FieldInfo field = typeof(FOW.FogOfWarRenderFeature).GetField("fowPass", BindingFlags.NonPublic | BindingFlags.Instance);
            if (field != null)
            {
                foreach (FOW.FogOfWarRenderFeature feature in Resources.FindObjectsOfTypeAll<FOW.FogOfWarRenderFeature>())
                {
                    if (field.GetValue(feature) is FOW.FogOfWarPass pass && !passes.Contains(pass))
                        passes.Add(pass);
                }
            }

            return passes;
        }

        private static void ShareJpg(string pngPath)
        {
            if (string.IsNullOrEmpty(pngPath) || !File.Exists(pngPath))
                return;

            var tex = new Texture2D(2, 2, TextureFormat.RGB24, false);
            try
            {
                if (!tex.LoadImage(File.ReadAllBytes(pngPath)))
                    return;

                string dir = Path.Combine(OutDir, "share");
                Directory.CreateDirectory(dir);
                File.WriteAllBytes(Path.Combine(dir, Path.GetFileNameWithoutExtension(pngPath) + ".jpg"), tex.EncodeToJPG(85));
            }
            finally
            {
                Object.DestroyImmediate(tex);
            }
        }
    }
}
