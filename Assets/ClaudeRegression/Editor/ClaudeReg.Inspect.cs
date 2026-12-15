using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CardsChaos.Cards;
using UnityEditor;
using UnityEngine;
using Zenject;
using Object = UnityEngine.Object;

namespace ClaudeRegression
{
    public static partial class ClaudeReg
    {
        // =========================================================================================
        // The close-up (inspect) light.
        //
        // Piotr saw a card held up to be read turn all black after a scene change in the editor.
        // PR #30 baked the environment lighting of both levels, wired the two close-up lamps again
        // and made them Important. A probe opens the close-up wherever a plan stands (after
        // Continue, after the portal, after a restart) and renders the room camera three times:
        // as it is, with the card's face swapped for flat grey, and grey again under lamps set to
        // one fixed brightness. The last number does not depend on the card's art or on how
        // bright its face is, so it can be compared between places and between the two levels.
        // =========================================================================================

        private const int ProbeWidth = 1280;
        private const int ProbeHeight = 800;

        // A grey face (sRGB 128) under the close-up light reads far above this; the black card read ~0.
        private const float CloseUpGreyFloor = 40f;

        // Level 2 against level 1, and the same level measured twice (after Continue, after the portal).
        private const float CloseUpLevelTolerance = 0.15f;
        private const float CloseUpSameLevelTolerance = 0.10f;

        private static Texture2D _probeGrey;

        private struct CloseUpReading
        {
            public bool Ok;
            public string Why;
            public float Art;
            public float GreyAsLit;
            public float Grey;
            public float FaceShare;
            public RectInt Area;
        }

        private static float BagFloat(string key, float fallback = -1f) =>
            float.TryParse(Bag(key), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;

        private static Texture2D ProbeGrey()
        {
            if (_probeGrey != null)
                return _probeGrey;

            _probeGrey = new Texture2D(4, 4, TextureFormat.RGBA32, false)
            {
                name = "ClaudeRegGrey",
                hideFlags = HideFlags.HideAndDontSave,
            };
            _probeGrey.SetPixels32(Enumerable.Repeat(new Color32(128, 128, 128, 255), 16).ToArray());
            _probeGrey.Apply();
            return _probeGrey;
        }

        /// <summary>
        /// Opens the close-up on a card in hand (picking one up when the hand is empty), measures it
        /// and closes it again. Never fatal: a probe that cannot run says why and leaves the plan alone.
        /// </summary>
        private static IEnumerator InspectProbe(string label)
        {
            if (_fatal)
                yield break;

            yield return DismissLetters();

            int level = RoomLevel;
            CardHand hand = FindAll<CardHand>().FirstOrDefault(h => h.isActiveAndEnabled) ?? FindAny<CardHand>();
            ICardInspector inspector = SceneResolve<ICardInspector>() ?? Resolve<ICardInspector>();
            Camera cam = MainCamera();
            if (hand == null || inspector == null || cam == null)
            {
                Observe(false, $"Close-up [{label}]: not measured (hand {hand != null}, close-up {inspector != null}, camera {cam != null})");
                yield break;
            }

            if (inspector.IsInspecting)
            {
                inspector.Close();
                yield return Sleep(0.5f);
            }

            Card copy = null;
            string source = "the card already in hand";
            if (hand.Cards.Count == 0)
            {
                Card pick = NearestFloorCard(cam.transform.position);
                source = "a card picked up off the floor";
                if (pick == null)
                {
                    copy = CopyCardForProbe(cam);
                    pick = copy;
                    source = "a copy of a card (none on the floor)";
                }

                if (pick == null || !hand.PickUp(pick))
                {
                    Observe(false, $"Close-up [{label}]: not measured, no card could be put in the hand");
                    if (copy != null)
                        Object.Destroy(copy.gameObject);
                    yield break;
                }

                yield return Sleep(1.2f);
            }

            if (hand.SelectedCard == null && hand.Cards.Count > 0)
                hand.Select(hand.Cards[0]);

            // The close-up only moves the card while a mouse (or the pad) is there to read, and
            // tilts it after the cursor: batchmode has no mouse of its own, so one is put in the
            // middle of the screen, where the card hangs straight.
            QueueMouse(new Vector2(Screen.width * 0.5f, Screen.height * 0.5f), false);
            yield return null;

            Card selected = hand.SelectedCard;
            if (!Check(inspector.TryOpen(), $"Close-up [{label}]: opens on {Describe(selected)} ({source})"))
            {
                DropProbeCopy(hand, copy);
                yield break;
            }

            // The card glides to the anchor and the lamps fade in over 0.3 s.
            yield return Sleep(1.5f);
            Transform anchor = GetOr<Transform>(hand, "inspectAnchor", null);
            Card held = GetOr<Card>(inspector, "_card", null);
            if (anchor != null && held != null)
            {
                yield return Wait(() => held == null || Vector3.Distance(held.transform.position, anchor.position) < 0.01f, 3,
                    "card at the close-up anchor", quiet: true);
                if (held != null)
                    Observe(_lastWaitOk, $"Close-up [{label}]: the card is at the close-up anchor " +
                                         $"({Vector3.Distance(held.transform.position, anchor.position):0.000} m off; anchor {F(anchor.position)}, " +
                                         $"camera {F(cam.transform.position)})");
            }

            CloseUpReading reading = ReadCloseUp(label, level, inspector, cam);

            inspector.Close();
            yield return Wait(() => !inspector.IsInspecting, 3, "close-up closed", quiet: true);
            yield return Sleep(0.5f);
            DropProbeCopy(hand, copy);

            if (!reading.Ok)
            {
                Observe(false, $"Close-up [{label}]: not measured - {reading.Why}");
                yield break;
            }

            // Swapping the face for grey changes the card's pixels and nothing else. A bright area
            // that did not change is the room, not the card: the probe missed it, which says
            // nothing either way about the light. A dark area that did not change is the black card.
            if (reading.FaceShare < 0.3f && reading.Grey >= CloseUpGreyFloor)
            {
                Observe(false, $"Close-up [{label}]: not measured - the card is not in the measured area " +
                               $"({reading.FaceShare:P0} of it changed with the face; see the closeup shot)");
                yield break;
            }

            Check(reading.Grey >= CloseUpGreyFloor,
                $"Close-up [{label}]: not black - a grey face reads {reading.Grey:0.0} of 255 under the close-up light " +
                $"(floor {CloseUpGreyFloor:0}; {reading.GreyAsLit:0.0} with the lamps as set for this card; " +
                $"{reading.FaceShare:P0} of the area is the face)");
            Observe(reading.Art >= 25f, $"Close-up [{label}]: the card's own art reads {reading.Art:0.0} of 255");

            string labels = Bag("inspect.labels", string.Empty);
            SetBag("inspect.labels", string.IsNullOrEmpty(labels) ? label : labels + "|" + label);
            SetBag($"inspect.{label}.level", level);
            SetBag($"inspect.{label}.grey", reading.Grey.ToString("0.###", CultureInfo.InvariantCulture));
            SetBag($"inspect.{label}.art", reading.Art.ToString("0.###", CultureInfo.InvariantCulture));
        }

        private static CloseUpReading ReadCloseUp(string label, int level, ICardInspector inspector, Camera cam)
        {
            var reading = new CloseUpReading();
            try
            {
                Card card = GetOr<Card>(inspector, "_card", null);
                MeshRenderer renderer = card == null ? null : GetOr<MeshRenderer>(card, "_renderer", null) ?? card.GetComponent<MeshRenderer>();
                if (renderer == null)
                {
                    reading.Why = "no renderer on the card in the close-up";
                    return reading;
                }

                // What the scene gives the card: the environment PR #30 bakes, and the two lamps.
                string environment = LightingEnvironment(out float ambient, out bool blackReflection);
                Note("INFO", $"Close-up [{label}] level {level} environment: {environment}");
                Check(ambient > 0.005f,
                    $"Close-up [{label}]: level {level} has environment light (ambient {ambient:0.000}; 0 in the editor without the baked LightingData)");
                Check(!blackReflection, $"Close-up [{label}]: the default reflection is not the black cube");

                object lamps = GetOr<object>(inspector, "_light", null);
                Check(lamps != null, $"Close-up [{label}]: the close-up lamps are wired (CardsInstaller.inspectLight)");
                float lampsNow = lamps != null ? GetOr(lamps, "_intensity", -1f) : -1f;
                if (lamps != null)
                    DescribeLamps(label, lamps, renderer);

                int layer = card.gameObject.layer;
                Note("INFO", $"Close-up [{label}]: {Describe(card)}, face luminance {card.FaceLuminance:0.00}, " +
                             $"layer {LayerMask.LayerToName(layer)}, rendering layers {renderer.renderingLayerMask}, " +
                             $"reflection probes {renderer.reflectionProbeUsage}, drawn by {CamerasDrawing(layer)}");

                RectInt area = CardArea(renderer.bounds, cam);
                reading.Area = area;

                // Drawn through the room camera with the held-card layer added: the overlay camera
                // that normally draws it is not part of a manual render. The lights that reach the
                // card do not depend on which camera draws it.
                Color32[] art = RenderWorld(cam, layer);
                Color32[] greyAsLit;
                Color32[] grey;

                var saved = new MaterialPropertyBlock();
                renderer.GetPropertyBlock(saved);
                bool hadBlock = !saved.isEmpty;
                try
                {
                    var block = new MaterialPropertyBlock();
                    renderer.GetPropertyBlock(block);
                    block.SetTexture("_FrontTex", ProbeGrey());
                    block.SetTexture("_BackTex", ProbeGrey());
                    renderer.SetPropertyBlock(block);
                    greyAsLit = RenderWorld(cam, layer);

                    if (lamps != null)
                    {
                        object fixedIntensity = Call(lamps, "IntensityFor", 0.5f);
                        Call(lamps, "Apply", fixedIntensity is float f ? f : 0.03f);
                    }

                    grey = RenderWorld(cam, layer);
                }
                finally
                {
                    renderer.SetPropertyBlock(hadBlock ? saved : null);
                    if (lamps != null && lampsNow >= 0f)
                        Call(lamps, "Apply", lampsNow);
                }

                // Where the card is on the render: every pixel that changed when only the face was
                // swapped for grey. Read straight off the pixels, so it holds whichever camera of the
                // stack drew the card and wherever the close-up put it. A projected box is only the
                // fallback, for a card that is too dark for the swap to show (the black card itself).
                int faceMinX = ProbeWidth, faceMaxX = -1, faceMinY = ProbeHeight, faceMaxY = -1;
                double maskArt = 0, maskGreyAsLit = 0, maskGrey = 0;
                int maskCount = 0;
                for (int y = 0; y < ProbeHeight; y++)
                {
                    int row = y * ProbeWidth;
                    for (int x = 0; x < ProbeWidth; x++)
                    {
                        int i = row + x;
                        Color32 a = art[i];
                        Color32 g = greyAsLit[i];
                        if (Math.Abs(a.r - g.r) + Math.Abs(a.g - g.g) + Math.Abs(a.b - g.b) < 24)
                            continue;

                        maskArt += Luma(a);
                        maskGreyAsLit += Luma(g);
                        maskGrey += Luma(grey[i]);
                        maskCount++;
                        if (x < faceMinX) faceMinX = x;
                        if (x > faceMaxX) faceMaxX = x;
                        if (y < faceMinY) faceMinY = y;
                        if (y > faceMaxY) faceMaxY = y;
                    }
                }

                const int MinFacePixels = 4000;
                if (maskCount >= MinFacePixels)
                {
                    var faceBox = new RectInt(faceMinX, faceMinY, faceMaxX - faceMinX + 1, faceMaxY - faceMinY + 1);
                    reading.Area = faceBox;
                    reading.Art = (float)(maskArt / maskCount);
                    reading.GreyAsLit = (float)(maskGreyAsLit / maskCount);
                    reading.Grey = (float)(maskGrey / maskCount);
                    reading.FaceShare = 1f;
                    reading.Ok = true;

                    Note("INFO", $"Close-up [{label}]: face found on the render at x {faceBox.xMin}-{faceBox.xMax}, y {faceBox.yMin}-{faceBox.yMax} " +
                                 $"of {ProbeWidth}x{ProbeHeight} ({maskCount} px; projected box was x {area.xMin}-{area.xMax}, y {area.yMin}-{area.yMax}); " +
                                 $"art {reading.Art:0.0}, grey as lit {reading.GreyAsLit:0.0}, grey under fixed lamps {reading.Grey:0.0}");

                    SaveProbeImage($"closeup_level{level}_{label}", art, faceBox);
                    SaveProbeImage($"closeup_level{level}_{label}_grey", grey, faceBox);
                    return reading;
                }

                double sumArt = 0, sumGreyAsLit = 0, sumGrey = 0;
                int count = 0, face = 0;
                for (int y = area.yMin; y < area.yMax; y++)
                {
                    int row = y * ProbeWidth;
                    for (int x = area.xMin; x < area.xMax; x++)
                    {
                        int i = row + x;
                        Color32 a = art[i];
                        Color32 g = greyAsLit[i];
                        sumArt += Luma(a);
                        sumGreyAsLit += Luma(g);
                        sumGrey += Luma(grey[i]);
                        count++;
                        if (Math.Abs(a.r - g.r) + Math.Abs(a.g - g.g) + Math.Abs(a.b - g.b) >= 24)
                            face++;
                    }
                }

                if (count == 0)
                {
                    reading.Why = $"empty area {area}";
                    return reading;
                }

                reading.Art = (float)(sumArt / count);
                reading.GreyAsLit = (float)(sumGreyAsLit / count);
                reading.Grey = (float)(sumGrey / count);
                reading.FaceShare = face / (float)count;
                reading.Ok = true;

                Note("INFO", $"Close-up [{label}]: only {maskCount} px changed with the face; projected area x {area.xMin}-{area.xMax}, " +
                             $"y {area.yMin}-{area.yMax} of {ProbeWidth}x{ProbeHeight}; " +
                             $"art {reading.Art:0.0}, grey as lit {reading.GreyAsLit:0.0}, grey under fixed lamps {reading.Grey:0.0}");

                SaveProbeImage($"closeup_level{level}_{label}", art, area);
                SaveProbeImage($"closeup_level{level}_{label}_grey", grey, area);
            }
            catch (Exception e)
            {
                reading.Ok = false;
                reading.Why = $"{e.GetType().Name}: {e.Message}";
            }

            return reading;
        }

        private static float Luma(Color32 c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

        private static string LightingEnvironment(out float ambient, out bool blackReflection)
        {
            var directions = new[] { Vector3.up, Vector3.forward, Vector3.down };
            var colours = new Color[directions.Length];
            RenderSettings.ambientProbe.Evaluate(directions, colours);
            ambient = colours.Average(c => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b);

            Texture reflection = ReflectionProbe.defaultTexture;
            string reflectionName = reflection != null ? reflection.name : "none";
            blackReflection = reflection == null || reflectionName.IndexOf("Black", StringComparison.OrdinalIgnoreCase) >= 0;

            string Rgb(Color c) => string.Format(CultureInfo.InvariantCulture, "({0:0.000}, {1:0.000}, {2:0.000})", c.r, c.g, c.b);

            return $"ambient {RenderSettings.ambientMode} x{RenderSettings.ambientIntensity:0.00}, probe up {Rgb(colours[0])} " +
                   $"front {Rgb(colours[1])} down {Rgb(colours[2])}; default reflection '{reflectionName}' " +
                   $"({(reflection != null ? reflection.width : 0)} px) x{RenderSettings.reflectionIntensity:0.00}; " +
                   $"skybox '{(RenderSettings.skybox != null ? RenderSettings.skybox.name : "none")}'; lightmaps {LightmapSettings.lightmaps.Length}";
        }

        private static void DescribeLamps(string label, object lamps, Renderer card)
        {
            foreach (string field in new[] { "warmLamp", "coolLamp" })
            {
                Light lamp = GetOr<Light>(lamps, field, null);
                if (lamp == null)
                {
                    Observe(false, $"Close-up [{label}]: {field} is not set on the close-up light");
                    continue;
                }

                Component data = lamp.GetComponent("UniversalAdditionalLightData");
                object layers = data != null ? GetOr<object>(data, "renderingLayers", null) : null;
                uint mask = layers is uint u ? u : layers is int n ? (uint)n : (uint)lamp.renderingLayerMask;

                Check(lamp.isActiveAndEnabled && lamp.intensity > 0f,
                    $"Close-up [{label}]: {field} is on ({lamp.intensity:0.000}, range {lamp.range:0.00})");
                Observe((card.renderingLayerMask & mask) != 0,
                    $"Close-up [{label}]: {field} reaches the card's rendering layer (lamp {mask}, card {card.renderingLayerMask})");
                Observe(lamp.renderMode == LightRenderMode.ForcePixel,
                    $"Close-up [{label}]: {field} render mode {lamp.renderMode} (Important = ForcePixel)");
            }
        }

        private static string CamerasDrawing(int layer)
        {
            IEnumerable<string> names = Camera.allCameras
                .Where(c => (c.cullingMask & (1 << layer)) != 0)
                .Select(c =>
                {
                    Component data = c.GetComponent("UniversalAdditionalCameraData");
                    object type = data != null ? GetOr<object>(data, "renderType", null) : null;
                    return $"{c.name} ({type ?? "?"}, fov {c.fieldOfView:0.#})";
                });

            string list = string.Join(", ", names);
            return list.Length == 0 ? "no enabled camera" : list;
        }

        /// <summary>
        /// The middle of the card on the probe render: its bounds projected through the camera the
        /// probe renders with, at the probe's aspect, shrunk to the central 60% so a slight tilt
        /// stays inside.
        /// </summary>
        private static RectInt CardArea(Bounds bounds, Camera view)
        {
            float aspect = (float)ProbeWidth / ProbeHeight;
            Matrix4x4 viewProjection = Matrix4x4.Perspective(view.fieldOfView, aspect, view.nearClipPlane, view.farClipPlane)
                                       * view.worldToCameraMatrix;

            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            Vector3 c = bounds.center;
            Vector3 e = bounds.extents;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector4(
                    c.x + ((i & 1) == 0 ? -e.x : e.x),
                    c.y + ((i & 2) == 0 ? -e.y : e.y),
                    c.z + ((i & 4) == 0 ? -e.z : e.z),
                    1f);
                Vector4 clip = viewProjection * corner;
                if (clip.w <= 0.0001f)
                    continue;

                float sx = (clip.x / clip.w * 0.5f + 0.5f) * ProbeWidth;
                float sy = (clip.y / clip.w * 0.5f + 0.5f) * ProbeHeight;
                minX = Mathf.Min(minX, sx);
                maxX = Mathf.Max(maxX, sx);
                minY = Mathf.Min(minY, sy);
                maxY = Mathf.Max(maxY, sy);
            }

            float w = maxX - minX;
            float h = maxY - minY;
            if (!(w >= 20f && h >= 20f) || w > ProbeWidth * 4 || h > ProbeHeight * 4)
            {
                // Nothing sensible came out: the middle of the screen, where the close-up hangs.
                return new RectInt(ProbeWidth * 45 / 100, ProbeHeight * 40 / 100, ProbeWidth / 10, ProbeHeight / 5);
            }

            int x0 = Mathf.Clamp(Mathf.RoundToInt(minX + w * 0.2f), 0, ProbeWidth - 1);
            int x1 = Mathf.Clamp(Mathf.RoundToInt(maxX - w * 0.2f), x0 + 1, ProbeWidth);
            int y0 = Mathf.Clamp(Mathf.RoundToInt(minY + h * 0.2f), 0, ProbeHeight - 1);
            int y1 = Mathf.Clamp(Mathf.RoundToInt(maxY - h * 0.2f), y0 + 1, ProbeHeight);
            return new RectInt(x0, y0, x1 - x0, y1 - y0);
        }

        private static Color32[] RenderWorld(Camera cam, int extraLayer)
        {
            var rt = new RenderTexture(ProbeWidth, ProbeHeight, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            rt.Create();
            RenderTexture before = cam.targetTexture;
            int mask = cam.cullingMask;
            float near = cam.nearClipPlane;
            try
            {
                cam.targetTexture = rt;
                if (extraLayer >= 0 && extraLayer < 32)
                    cam.cullingMask = mask | (1 << extraLayer);
                cam.nearClipPlane = Mathf.Min(near, 0.01f);
                cam.Render();
                return ReadBack(rt);
            }
            finally
            {
                cam.targetTexture = before;
                cam.cullingMask = mask;
                cam.nearClipPlane = near;
                rt.Release();
                Object.DestroyImmediate(rt);
            }
        }

        private static void SaveProbeImage(string name, Color32[] pixels, RectInt area)
        {
            try
            {
                var copy = (Color32[])pixels.Clone();
                var mark = new Color32(255, 40, 40, 255);
                for (int x = area.xMin; x < area.xMax; x++)
                {
                    copy[area.yMin * ProbeWidth + x] = mark;
                    copy[(area.yMax - 1) * ProbeWidth + x] = mark;
                }

                for (int y = area.yMin; y < area.yMax; y++)
                {
                    copy[y * ProbeWidth + area.xMin] = mark;
                    copy[y * ProbeWidth + area.xMax - 1] = mark;
                }

                int counter = SessionState.GetInt(KeyShotCounter, 0) + 1;
                SessionState.SetInt(KeyShotCounter, counter);
                string file = $"{counter:000}_{Sanitize(name)}_{ProbeWidth}x{ProbeHeight}.png";

                var texture = new Texture2D(ProbeWidth, ProbeHeight, TextureFormat.RGBA32, false);
                texture.SetPixels32(copy);
                texture.Apply();
                File.WriteAllBytes(Path.Combine(OutDir, "shots", file), texture.EncodeToPNG());
                Object.DestroyImmediate(texture);

                Append("shots.txt", $"{file}\tstep {_stepId}\t{_context}\tclose-up probe (red frame = measured area)");
                Note("SHOT", file);
            }
            catch (Exception e)
            {
                Note("INFO", $"(probe image '{name}' not saved: {e.GetType().Name}: {e.Message})");
            }
        }

        private static Card NearestFloorCard(Vector3 from) =>
            FloorCards()
                .Where(c => !c.IsHeld)
                .OrderBy(c => (c.transform.position - from).sqrMagnitude)
                .FirstOrDefault();

        /// <summary>
        /// A copy of any card in the scene, made through the scene's container so it is wired like
        /// a real one (the close-up settings decide how it is lit). Only for a room with no card
        /// on the floor; dropped again after the probe.
        /// </summary>
        private static Card CopyCardForProbe(Camera cam)
        {
            Card source = FindAll<Card>().FirstOrDefault(c => c != null && c.Identity != null && !c.IsHeld
                                                              && c.GetComponentInParent<Vesolovsky.Game.Letters.EpilogueCard>() == null);
            if (source == null)
                return null;

            Vector3 at = cam.transform.position + cam.transform.forward * 0.6f;
            DiContainer container = SceneContainer();
            GameObject copy = container != null
                ? container.InstantiatePrefab(source.gameObject, at, Quaternion.identity, null)
                : Object.Instantiate(source.gameObject, at, Quaternion.identity);
            copy.name = "ClaudeRegProbeCard";
            copy.SetActive(true);
            return copy.GetComponent<Card>();
        }

        private static void DropProbeCopy(CardHand hand, Card copy)
        {
            if (copy == null)
                return;

            if (hand != null && hand.Cards.Contains(copy))
                hand.TryRemove(copy);
            Object.Destroy(copy.gameObject);
        }

        /// <summary>Compares every probe of the plan: each level against itself, level 2 against level 1.</summary>
        private static IEnumerator InspectCompare(string id)
        {
            BeginStep(id, "Close-up light: the same after Continue and the portal, level 2 as bright as level 1");

            var rows = new List<(string Label, int Level, float Grey, float Art)>();
            foreach (string label in (Bag("inspect.labels", string.Empty) ?? string.Empty)
                         .Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).Distinct())
            {
                float grey = BagFloat($"inspect.{label}.grey");
                if (grey >= 0f)
                    rows.Add((label, BagInt($"inspect.{label}.level"), grey, BagFloat($"inspect.{label}.art")));
            }

            foreach (var r in rows)
                Note("INFO", $"Close-up [{r.Label}]: level {r.Level}, grey face {r.Grey:0.0}, card art {r.Art:0.0}");

            if (Check(rows.Count >= 2, $"Close-up measured {rows.Count} time(s)"))
            {
                foreach (IGrouping<int, (string Label, int Level, float Grey, float Art)> group in rows.GroupBy(r => r.Level))
                {
                    if (group.Count() < 2)
                        continue;

                    float min = group.Min(r => r.Grey);
                    float max = group.Max(r => r.Grey);
                    Check(max <= min * (1f + CloseUpSameLevelTolerance),
                        $"Level {group.Key}: the close-up is equally bright each time " +
                        $"({string.Join(", ", group.Select(r => $"{r.Label} {r.Grey:0.0}"))})");
                }

                var first = rows.Where(r => r.Level == 1).ToList();
                var second = rows.Where(r => r.Level == 2).ToList();
                if (first.Count > 0 && second.Count > 0)
                {
                    float a1 = first.Average(r => r.Grey);
                    float a2 = second.Average(r => r.Grey);
                    float ratio = a2 / Mathf.Max(a1, 0.001f);
                    Check(Mathf.Abs(ratio - 1f) <= CloseUpLevelTolerance,
                        $"Level 2 close-up as bright as level 1: grey face {a2:0.0} against {a1:0.0} (x{ratio:0.00}, tolerance {CloseUpLevelTolerance:P0})");
                }
                else
                {
                    Observe(false, "Close-up not measured on both levels");
                }
            }

            EndStep();
            yield break;
        }

        // =========================================================================================
        // inspect: the close-up probe on its own (pr28 runs the same probes inside its steps)
        // =========================================================================================

        private static IEnumerator InspectSession()
        {
            yield return BootStep("1");
            yield return Guarded(Pr28Continue, "3", "Continue loads the saved level's room");
            yield return Guarded(Pr28PortalAway, "5", "Portal to the other level");
            yield return Guarded(Pr28ContinueOther, "6", "Menu, Continue loads the other level's room");
            yield return Guarded(Pr28PortalBack, "7", "Portal back");
            yield return Guarded(InspectBackToMenu, "8", "Back to the menu through the pause");
        }

        private static IEnumerator InspectBackToMenu()
        {
            BeginStep("8", "Back to the menu through the pause");
            yield return ReturnToMenuThroughPause();
            EndStep();
        }

        private static IEnumerator InspectSession2()
        {
            yield return BootStep("10");
            yield return Guarded(Pr28Session2Continue, "11", "Fresh domain: Continue into the saved level");
            yield return InspectCompare("12");
        }
    }
}
