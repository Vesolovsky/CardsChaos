using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Vesolovsky.Core.UISystem.UIComponents;
using Object = UnityEngine.Object;

namespace ClaudeRegression
{
    /// <summary>
    /// Screenshots of the running game at any resolution, from batchmode (no game view).
    ///
    /// The room is rendered by its own camera into a render texture. The screen-space overlay UI
    /// is then rendered on its own by a capture camera - every root overlay canvas is switched to
    /// that camera for the moment of the shot, with its Canvas Scaler's scale worked out for the
    /// shot's size - twice, over black and over white. The two give each pixel's colour and
    /// coverage exactly (difference matting), so the UI is laid over the room the way the overlay
    /// would draw it, with no post-processing on it. Everything is put back before the next frame.
    ///
    /// While the canvases are at the shot's size, every visible label is measured: text that does
    /// not fit its box, runs off the screen, or is drawn with a missing glyph is listed as FIT.
    /// </summary>
    public static partial class ClaudeReg
    {
        private static readonly MethodInfo FrameInvalidate =
            typeof(AspectFrame).GetMethod("Invalidate", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly MethodInfo FrameFit =
            typeof(AspectFrame).GetMethod("Fit", BindingFlags.Instance | BindingFlags.NonPublic);

        private static Vector2Int[] ShotSizes()
        {
            string arg = Arg("-claudeRes");
            var sizes = new List<Vector2Int>();
            if (!string.IsNullOrWhiteSpace(arg))
            {
                foreach (string part in arg.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string[] wh = part.ToLowerInvariant().Split('x');
                    if (wh.Length == 2 && int.TryParse(wh[0], out int w) && int.TryParse(wh[1], out int h) && w > 0 && h > 0)
                        sizes.Add(new Vector2Int(w, h));
                }
            }

            if (sizes.Count == 0)
            {
                sizes.Add(new Vector2Int(1920, 1080));
                sizes.Add(new Vector2Int(1280, 800));
            }

            return sizes.ToArray();
        }

        /// <summary>The current frame at every requested resolution (one editor tick between shots).</summary>
        private static IEnumerator Shot(string name, params Vector2Int[] sizes)
        {
            if (sizes == null || sizes.Length == 0)
                sizes = ShotSizes();

            foreach (Vector2Int size in sizes)
            {
                try
                {
                    ShootNow(name, size.x, size.y, MainCamera(), null);
                }
                catch (Exception e)
                {
                    Note("INFO", $"(screenshot '{name}' {size.x}x{size.y} failed: {e.GetType().Name}: {e.Message})");
                }

                yield return null;
            }
        }

        /// <summary>The room seen from a given eye position, without the UI (for things lying in the room).</summary>
        private static void ShootFrom(string name, Vector3 eye, Vector3 lookAt, int width = 1280, int height = 800, float fov = -1f)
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
            try
            {
                t.position = eye;
                t.rotation = Quaternion.LookRotation(lookAt - eye, Vector3.up);
                if (fov > 0f)
                    main.fieldOfView = fov;
                ShootNow(name, width, height, main, withUi: false);
            }
            catch (Exception e)
            {
                Note("INFO", $"(screenshot '{name}' failed: {e.GetType().Name}: {e.Message})");
            }
            finally
            {
                t.position = position;
                t.rotation = rotation;
                main.fieldOfView = oldFov;
            }
        }

        private sealed class ScrollState
        {
            public ScrollRect Scroll;
            public Vector2 Normalized;
            public Vector2 Anchored;
        }

        private sealed class CanvasState
        {
            public Canvas Canvas;
            public RenderMode Mode;
            public Camera Camera;
            public float PlaneDistance;
            public CanvasScaler Scaler;
            public bool ScalerEnabled;
            public float ScaleFactor;
        }

        private static string ShootNow(string name, int width, int height, Camera world, bool? withUi = true)
        {
            bool ui = withUi ?? true;
            int counter = SessionState.GetInt(KeyShotCounter, 0) + 1;
            SessionState.SetInt(KeyShotCounter, counter);

            string file = $"{counter:000}_{Sanitize(name)}_{width}x{height}.png";
            string path = Path.Combine(OutDir, "shots", file);

            var rtWorld = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            rtWorld.Create();

            // 1. The room through its own camera, post-processing and all.
            bool hasWorld = false;
            if (world != null && world.isActiveAndEnabled)
            {
                RenderTexture before = world.targetTexture;
                world.targetTexture = rtWorld;

                // An overlay camera stacked on the room camera (HeldCardsCamera: the hand and the
                // close-up card) takes its projection from the batchmode screen, not from this
                // texture, so at any other size it draws them shifted and enlarged. Where it sits
                // where the room camera does and sees as wide, the room camera draws its layers for
                // the shot instead - the picture the player gets, minus the overlay's depth clear.
                int maskBefore = world.cullingMask;
                var overlays = new List<Camera>();
                var stackData = world.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                if (stackData != null && stackData.cameraStack != null)
                {
                    foreach (Camera overlay in stackData.cameraStack)
                    {
                        if (overlay == null || !overlay.enabled || !overlay.gameObject.activeInHierarchy)
                            continue;

                        if (Mathf.Abs(overlay.fieldOfView - world.fieldOfView) > 0.01f
                            || (overlay.transform.position - world.transform.position).sqrMagnitude > 1e-6f
                            || Quaternion.Angle(overlay.transform.rotation, world.transform.rotation) > 0.01f)
                            continue;

                        world.cullingMask |= overlay.cullingMask;
                        overlay.enabled = false;
                        overlays.Add(overlay);
                    }
                }

                try
                {
                    world.Render();
                    hasWorld = true;
                }
                finally
                {
                    foreach (Camera overlay in overlays)
                        overlay.enabled = true;
                    world.cullingMask = maskBefore;
                    world.targetTexture = before;
                }
            }

            Color32[] worldPixels = ReadBack(rtWorld);
            if (!hasWorld)
            {
                for (int i = 0; i < worldPixels.Length; i++)
                    worldPixels[i] = new Color32(0, 0, 0, 255);
            }

            Color32[] result = worldPixels;
            var fit = new List<string>();

            // 2. The overlay UI on its own, over black and over white.
            if (ui)
            {
                List<Canvas> roots = FindAll<Canvas>()
                    .Where(c => c.isActiveAndEnabled && c.isRootCanvas && c.renderMode == RenderMode.ScreenSpaceOverlay)
                    .ToList();

                if (roots.Count > 0)
                {
                    var camGo = new GameObject("ClaudeRegUiCapture") { hideFlags = HideFlags.HideAndDontSave };
                    camGo.transform.position = new Vector3(0f, -50000f, 0f);
                    var uiCam = camGo.AddComponent<Camera>();
                    uiCam.orthographic = true;
                    uiCam.nearClipPlane = 0.01f;
                    uiCam.farClipPlane = 3f;
                    uiCam.clearFlags = CameraClearFlags.SolidColor;
                    uiCam.allowHDR = false;
                    uiCam.allowMSAA = false;
                    uiCam.cullingMask = ~0;
                    uiCam.enabled = false;

                    var rtUi = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    rtUi.Create();
                    uiCam.targetTexture = rtUi;

                    // The capture camera with nothing on it yet: what black and white come out as.
                    // A renderer feature that runs for every camera (the fog-of-war pass, say) tints
                    // or darkens this empty frame; the matte divides that back out, or every shot
                    // with UI would read darker than the game.
                    uiCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                    uiCam.Render();
                    Color32[] black0 = ReadBack(rtUi);
                    uiCam.backgroundColor = new Color(1f, 1f, 1f, 0f);
                    uiCam.Render();
                    Color32[] white0 = ReadBack(rtUi);
                    NoteCaptureBase(black0, white0);

                    var states = new List<CanvasState>();

                    // A scroll list keeps its offset in canvas units, and the batchmode screen has
                    // another aspect than most shot sizes, so a list scrolled to its end there stops
                    // short of its last rows in a 16:10 shot. Each list goes back to the same
                    // normalized place at the shot's size, and to its own offset afterwards.
                    List<ScrollState> scrolls = roots
                        .SelectMany(c => c.GetComponentsInChildren<ScrollRect>(false))
                        .Where(s => s.isActiveAndEnabled && s.content != null)
                        .Select(s => new ScrollState
                        {
                            Scroll = s,
                            Normalized = s.normalizedPosition,
                            Anchored = s.content.anchoredPosition,
                        })
                        .ToList();

                    try
                    {
                        foreach (Canvas canvas in roots)
                        {
                            var scaler = canvas.GetComponent<CanvasScaler>();
                            states.Add(new CanvasState
                            {
                                Canvas = canvas,
                                Mode = canvas.renderMode,
                                Camera = canvas.worldCamera,
                                PlaneDistance = canvas.planeDistance,
                                Scaler = scaler,
                                ScalerEnabled = scaler != null && scaler.enabled,
                                ScaleFactor = canvas.scaleFactor,
                            });

                            float scale = ScaleFor(scaler, width, height, canvas.scaleFactor);
                            if (scaler != null)
                                scaler.enabled = false;

                            canvas.renderMode = RenderMode.ScreenSpaceCamera;
                            canvas.worldCamera = uiCam;
                            canvas.planeDistance = 1f;
                            canvas.scaleFactor = scale;
                        }

                        Relayout(roots);
                        if (scrolls.Count > 0)
                        {
                            foreach (ScrollState s in scrolls)
                            {
                                if (s.Scroll == null)
                                    continue;

                                if (s.Scroll.vertical)
                                    s.Scroll.verticalNormalizedPosition = s.Normalized.y;
                                if (s.Scroll.horizontal)
                                    s.Scroll.horizontalNormalizedPosition = s.Normalized.x;
                                s.Scroll.velocity = Vector2.zero;
                            }

                            // Laid out and meshed again after the move: with only a canvas update,
                            // a glyph drawn by a fallback font's sub-mesh (the em dash in an
                            // upgrades row) stayed out of a 16:10 shot.
                            Relayout(roots);
                        }

                        MeasureLabels(roots, width, height, fit);
                        FindOverlappingLabels(roots, fit);
                        FindCoveredMenuText(uiCam, fit);
                        if (name.StartsWith("room", StringComparison.OrdinalIgnoreCase))
                            ReportScreenCovers(roots, width, height, file);
                        ReportCreditsCrossings(roots, width, fit);

                        uiCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                        uiCam.Render();
                        Color32[] black = ReadBack(rtUi);

                        uiCam.backgroundColor = new Color(1f, 1f, 1f, 0f);
                        uiCam.Render();
                        Color32[] white = ReadBack(rtUi);

                        result = Matte(worldPixels, black, white, black0, white0);
                    }
                    finally
                    {
                        foreach (CanvasState s in states)
                        {
                            if (s.Canvas == null)
                                continue;

                            s.Canvas.renderMode = s.Mode;
                            s.Canvas.worldCamera = s.Camera;
                            s.Canvas.planeDistance = s.PlaneDistance;
                            s.Canvas.scaleFactor = s.ScaleFactor;
                            if (s.Scaler != null)
                                s.Scaler.enabled = s.ScalerEnabled;
                        }

                        Relayout(roots.Where(c => c != null).ToList());

                        foreach (ScrollState s in scrolls)
                        {
                            if (s.Scroll == null || s.Scroll.content == null)
                                continue;

                            s.Scroll.content.anchoredPosition = s.Anchored;
                            s.Scroll.velocity = Vector2.zero;
                        }

                        if (scrolls.Count > 0)
                            Canvas.ForceUpdateCanvases();

                        uiCam.targetTexture = null;
                        rtUi.Release();
                        Object.DestroyImmediate(rtUi);
                        Object.DestroyImmediate(camGo);
                    }
                }
            }

            rtWorld.Release();
            Object.DestroyImmediate(rtWorld);

            // A render that could not get its textures (out of memory) leaves one flat colour.
            // Say so, rather than letting the shot read as "fit ok".
            bool flat = result.Length > 0;
            for (int i = 0; i < result.Length && flat; i += 97)
            {
                Color32 c = result[i];
                if (c.r != result[0].r || c.g != result[0].g || c.b != result[0].b)
                    flat = false;
            }

            if (flat)
            {
                fit.Insert(0, "BLANK SHOT: one flat colour, the render probably failed (out of memory?)");
                Note("NOTE", $"Shot {file} is one flat colour; the render probably failed");
            }

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            texture.SetPixels32(result);
            texture.Apply();
            File.WriteAllBytes(path, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);

            Append("shots.txt", $"{file}\tstep {_stepId}\t{_context}\t{(fit.Count == 0 ? "fit ok" : fit.Count + " FIT issue(s)")}");
            Note("SHOT", $"{file}{(fit.Count == 0 ? "" : $" ({fit.Count} label(s) do not fit)")}");
            foreach (string line in fit.Take(40))
                Note("FIT", $"[{file}] {line}");

            return path;
        }

        private static float ScaleFor(CanvasScaler scaler, int width, int height, float current)
        {
            if (scaler == null)
                return 1f;

            switch (scaler.uiScaleMode)
            {
                case CanvasScaler.ScaleMode.ScaleWithScreenSize:
                {
                    Vector2 reference = scaler.referenceResolution;
                    float wr = width / reference.x;
                    float hr = height / reference.y;
                    switch (scaler.screenMatchMode)
                    {
                        case CanvasScaler.ScreenMatchMode.Expand:
                            return Mathf.Min(wr, hr);
                        case CanvasScaler.ScreenMatchMode.Shrink:
                            return Mathf.Max(wr, hr);
                        default:
                        {
                            float logW = Mathf.Log(wr, 2f);
                            float logH = Mathf.Log(hr, 2f);
                            return Mathf.Pow(2f, Mathf.Lerp(logW, logH, scaler.matchWidthOrHeight));
                        }
                    }
                }

                case CanvasScaler.ScaleMode.ConstantPixelSize:
                    return scaler.scaleFactor;

                default:
                    return current > 0f ? current : 1f;
            }
        }

        private static void Relayout(List<Canvas> roots)
        {
            for (int pass = 0; pass < 3; pass++)
            {
                Canvas.ForceUpdateCanvases();

                foreach (Canvas root in roots)
                {
                    if (root == null)
                        continue;

                    foreach (AspectFrame frame in root.GetComponentsInChildren<AspectFrame>(true))
                    {
                        FrameInvalidate?.Invoke(frame, null);
                        FrameFit?.Invoke(frame, null);
                    }

                    foreach (RectTransform rect in root.GetComponentsInChildren<RectTransform>(false))
                    {
                        if (rect.GetComponent<LayoutGroup>() != null || rect.GetComponent<ContentSizeFitter>() != null)
                            LayoutRebuilder.ForceRebuildLayoutImmediate(rect);
                    }

                    foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(false))
                        text.ForceMeshUpdate(false, true);
                }
            }

            Canvas.ForceUpdateCanvases();
        }

        /// <summary>Lists visible labels that do not fit their box, leave the screen, or miss glyphs.</summary>
        private static void MeasureLabels(List<Canvas> roots, int width, int height, List<string> fit)
        {
            var screen = new Rect(-2f, -2f, width + 4f, height + 4f);

            foreach (Canvas root in roots)
            {
                Camera cam = root.worldCamera;
                foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(false))
                {
                    // The credits roll up through the screen on purpose: every line of the roll passes
                    // the middle of it sooner or later, so each is measured wherever it is now, and
                    // only a line wider than the screen counts as running off it.
                    bool rolling = text.GetComponentInParent<Vesolovsky.Game.Credits.CreditsController>() != null;

                    if (string.IsNullOrEmpty(text.text) || !IsVisible(text) || (!rolling && !IsUnmasked(text)))
                        continue;

                    Vector2 size = text.rectTransform.rect.size;
                    var problems = new List<string>();

                    if (text.isTextTruncated)
                        problems.Add("truncated");

                    if (text.isTextOverflowing && text.overflowMode != TextOverflowModes.Overflow)
                        problems.Add($"overflowing ({text.overflowMode})");

                    if (text.textInfo != null && text.textInfo.lineCount > 0)
                    {
                        if (text.renderedHeight > size.y + 2f && text.overflowMode == TextOverflowModes.Overflow)
                            problems.Add($"taller than its box ({text.renderedHeight:0} > {size.y:0})");

                        if (!text.enableWordWrapping && text.renderedWidth > size.x + 2f)
                            problems.Add($"wider than its box ({text.renderedWidth:0} > {size.x:0})");

                        // Drawn with TMP's stand-in for a character the font and its fallbacks lack.
                        int missing = 0;
                        for (int i = 0; i < text.textInfo.characterCount && i < text.textInfo.characterInfo.Length; i++)
                        {
                            TMP_CharacterInfo info = text.textInfo.characterInfo[i];
                            if (info.character == '□' && text.text.IndexOf('□') < 0)
                                missing++;
                        }

                        if (missing > 0)
                            problems.Add($"{missing} missing glyph(s) in {text.font?.name}");

                        // On screen? The drawn text's corners, in shot pixels - only the part a mask lets
                        // through, and only for text partly on the screen: text wholly off it, or
                        // wholly under its mask, is simply not shown (a folded label, a scrolled list).
                        Bounds b = text.textBounds;
                        if (b.size.sqrMagnitude > 0.0001f)
                        {
                            Vector3 min = text.rectTransform.TransformPoint(b.min);
                            Vector3 max = text.rectTransform.TransformPoint(b.max);
                            var drawn = Rect.MinMaxRect(Mathf.Min(min.x, max.x), Mathf.Min(min.y, max.y), Mathf.Max(min.x, max.x), Mathf.Max(min.y, max.y));
                            if (rolling)
                            {
                                float left = Mathf.Min(RectTransformUtility.WorldToScreenPoint(cam, min).x, RectTransformUtility.WorldToScreenPoint(cam, max).x);
                                float right = Mathf.Max(RectTransformUtility.WorldToScreenPoint(cam, min).x, RectTransformUtility.WorldToScreenPoint(cam, max).x);
                                if (left < screen.xMin || right > screen.xMax)
                                    problems.Add($"wider than the screen ({left:0}..{right:0} of {width} px)");
                            }
                            else if (ClipToMasks(text, ref drawn))
                            {
                                Vector2 sMin = RectTransformUtility.WorldToScreenPoint(cam, new Vector3(drawn.xMin, drawn.yMin, min.z));
                                Vector2 sMax = RectTransformUtility.WorldToScreenPoint(cam, new Vector3(drawn.xMax, drawn.yMax, max.z));
                                var onScreen = Rect.MinMaxRect(Mathf.Min(sMin.x, sMax.x), Mathf.Min(sMin.y, sMax.y), Mathf.Max(sMin.x, sMax.x), Mathf.Max(sMin.y, sMax.y));
                                if (onScreen.Overlaps(screen) && (!screen.Contains(onScreen.min) || !screen.Contains(onScreen.max)))
                                    problems.Add($"runs off the screen ({onScreen.xMin:0},{onScreen.yMin:0})-({onScreen.xMax:0},{onScreen.yMax:0})");
                            }
                        }
                    }

                    // The Steam Deck legibility floor: 26 reference pixels (about 17 px on the Deck's
                    // 800p), set on every UI prefab for Valve's text check. Measured where the label is
                    // drawn, every scale on the way included; only in Deck-sized shots.
                    if (height <= 800 && text.fontSize > 0f)
                    {
                        Vector2 o = RectTransformUtility.WorldToScreenPoint(cam, text.rectTransform.TransformPoint(Vector3.zero));
                        Vector2 up = RectTransformUtility.WorldToScreenPoint(cam, text.rectTransform.TransformPoint(new Vector3(0f, text.fontSize, 0f)));
                        float em = Vector2.Distance(o, up);
                        float reference = root.scaleFactor > 0f ? em / root.scaleFactor : em;
                        if (reference < 25.5f)
                            problems.Add($"small text ({reference:0.#} reference px, {em:0.#} px in this shot)");
                    }

                    if (problems.Count > 0)
                    {
                        string shown = (text.text ?? string.Empty).Replace("\n", "\\n");
                        if (shown.Length > 90)
                            shown = shown.Substring(0, 90) + "...";
                        fit.Add($"{PathOf(text.transform)} '{shown}' box {size.x:0}x{size.y:0} font {text.fontSize:0.#}{(text.enableAutoSizing ? " (auto)" : "")}: {string.Join(", ", problems)}");
                    }
                }
            }
        }

        /// <summary>
        /// Lists pairs of visible labels whose drawn text overlaps on the screen ("teksty na siebie
        /// nachodzą"). Measured on the glyphs actually drawn, not on the boxes, so two labels whose
        /// boxes overlap by design but whose words do not are left alone. Rotated labels (the menu's
        /// fanned cards lie over one another on purpose) and a label over its own copy (a shadow)
        /// are skipped.
        /// </summary>
        private static void FindOverlappingLabels(List<Canvas> roots, List<string> fit)
        {
            foreach (Canvas root in roots)
            {
                Camera cam = root.worldCamera;
                var drawn = new List<KeyValuePair<TMP_Text, Rect>>();

                foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(false))
                {
                    if (string.IsNullOrWhiteSpace(text.text) || !IsVisible(text) || !IsUnmasked(text))
                        continue;

                    if (text.textInfo == null || text.textInfo.characterCount == 0)
                        continue;

                    float tilt = Mathf.Abs(Mathf.DeltaAngle(0f, text.rectTransform.eulerAngles.z));
                    if (tilt > 2f)
                        continue;

                    Bounds b = text.textBounds;
                    if (b.size.x <= 0.01f || b.size.y <= 0.01f)
                        continue;

                    Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, text.rectTransform.TransformPoint(b.min));
                    Vector2 c = RectTransformUtility.WorldToScreenPoint(cam, text.rectTransform.TransformPoint(b.max));
                    Rect rect = Rect.MinMaxRect(Mathf.Min(a.x, c.x), Mathf.Min(a.y, c.y), Mathf.Max(a.x, c.x), Mathf.Max(a.y, c.y));
                    if (rect.width * rect.height < 20f)
                        continue;

                    drawn.Add(new KeyValuePair<TMP_Text, Rect>(text, rect));
                }

                for (int i = 0; i < drawn.Count; i++)
                {
                    for (int j = i + 1; j < drawn.Count; j++)
                    {
                        TMP_Text t1 = drawn[i].Key;
                        TMP_Text t2 = drawn[j].Key;
                        Rect r1 = drawn[i].Value;
                        Rect r2 = drawn[j].Value;

                        if (!r1.Overlaps(r2))
                            continue;

                        if (t1.transform.IsChildOf(t2.transform) || t2.transform.IsChildOf(t1.transform))
                            continue;

                        float w = Mathf.Min(r1.xMax, r2.xMax) - Mathf.Max(r1.xMin, r2.xMin);
                        float h = Mathf.Min(r1.yMax, r2.yMax) - Mathf.Max(r1.yMin, r2.yMin);
                        float overlap = w * h;
                        float smaller = Mathf.Min(r1.width * r1.height, r2.width * r2.height);
                        if (overlap < 40f || overlap < 0.15f * smaller)
                            continue;

                        // The same words drawn twice in one place: a shadow or outline copy.
                        if (t1.text == t2.text && Vector2.Distance(r1.center, r2.center) < 6f)
                            continue;

                        fit.Add($"OVERLAP {PathOf(t1.transform)} '{Short(t1.text)}' and {PathOf(t2.transform)} '{Short(t2.text)}' " +
                                $"({overlap:0} px², {100f * overlap / Mathf.Max(1f, smaller):0}% of the smaller)");
                    }
                }
            }
        }

        private static string Short(string s)
        {
            s = (s ?? string.Empty).Replace("\n", "\\n");
            return s.Length > 50 ? s.Substring(0, 50) + "..." : s;
        }

        /// <summary>
        /// Cuts a world-space rectangle down to what every RectMask2D and Mask above the label lets
        /// through. False when nothing of it is left.
        /// </summary>
        private static bool ClipToMasks(TMP_Text text, ref Rect drawn)
        {
            var corners = new Vector3[4];
            for (Transform t = text.transform.parent; t != null; t = t.parent)
            {
                // Compared with != rather than matched with "is": in the editor GetComponent hands
                // back a stand-in object for a missing component, which "is" would take for real.
                RectMask2D rectMask = t.GetComponent<RectMask2D>();
                Mask stencilMask = t.GetComponent<Mask>();
                bool clips = (rectMask != null && rectMask.enabled) || (stencilMask != null && stencilMask.enabled);
                var rt = t as RectTransform;
                if (!clips || rt == null)
                    continue;

                rt.GetWorldCorners(corners);
                var maskRect = Rect.MinMaxRect(
                    Mathf.Min(corners[0].x, corners[2].x), Mathf.Min(corners[0].y, corners[2].y),
                    Mathf.Max(corners[0].x, corners[2].x), Mathf.Max(corners[0].y, corners[2].y));
                float xMin = Mathf.Max(drawn.xMin, maskRect.xMin);
                float yMin = Mathf.Max(drawn.yMin, maskRect.yMin);
                float xMax = Mathf.Min(drawn.xMax, maskRect.xMax);
                float yMax = Mathf.Min(drawn.yMax, maskRect.yMax);
                if (xMax <= xMin || yMax <= yMin)
                    return false;

                drawn = Rect.MinMaxRect(xMin, yMin, xMax, yMax);
            }

            return true;
        }

        /// <summary>
        /// Big see-through graphics over a room shot - the kind that dims the whole picture. Listed
        /// for the report, not judged.
        /// </summary>
        private static void ReportScreenCovers(List<Canvas> roots, int width, int height, string file)
        {
            float screenArea = Mathf.Max(1f, width * (float)height);
            var corners = new Vector3[4];
            int listed = 0;
            foreach (Canvas root in roots)
            {
                Camera cam = root.worldCamera;
                foreach (Graphic g in root.GetComponentsInChildren<Graphic>(false))
                {
                    if (g == null || !g.isActiveAndEnabled || g is TMP_Text)
                        continue;

                    float alpha = g.color.a * g.canvasRenderer.GetAlpha();
                    for (Transform t = g.transform; t != null; t = t.parent)
                    {
                        CanvasGroup group = t.GetComponent<CanvasGroup>();
                        if (group == null)
                            continue;

                        alpha *= group.alpha;
                        if (group.ignoreParentGroups)
                            break;
                    }

                    if (alpha < 0.05f)
                        continue;

                    g.rectTransform.GetWorldCorners(corners);
                    Vector2 a = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
                    Vector2 c = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
                    float w = Mathf.Clamp(Mathf.Max(a.x, c.x), 0f, width) - Mathf.Clamp(Mathf.Min(a.x, c.x), 0f, width);
                    float h = Mathf.Clamp(Mathf.Max(a.y, c.y), 0f, height) - Mathf.Clamp(Mathf.Min(a.y, c.y), 0f, height);
                    float share = w * h / screenArea;
                    if (share < 0.5f)
                        continue;

                    string sprite = g is Image image && image.sprite != null ? $", sprite '{image.sprite.name}'" : string.Empty;
                    Note("INFO", $"[{file}] UI over {share:P0} of the screen: {PathOf(g.transform)} ({g.GetType().Name}, colour " +
                                 $"{g.color.r:0.00}/{g.color.g:0.00}/{g.color.b:0.00}, alpha {alpha:0.00}{sprite})");
                    if (++listed >= 6)
                        return;
                }
            }
        }

        /// <summary>
        /// The credits climb through the corner where the skip hint stands. A line whose drawn
        /// width reaches into the hint's columns passes through the hint on its way up, at any
        /// moment of the roll, so every line is judged wherever it is now.
        /// </summary>
        private static void ReportCreditsCrossings(List<Canvas> roots, int width, List<string> fit)
        {
            foreach (Canvas root in roots)
            {
                var credits = root.GetComponentInChildren<Vesolovsky.Game.Credits.CreditsController>(true);
                if (credits == null)
                    continue;

                var content = GetOr<RectTransform>(credits, "content", null);
                if (content == null)
                    continue;

                Camera cam = root.worldCamera;
                var hints = new List<KeyValuePair<TMP_Text, Vector2>>();
                var lines = new List<KeyValuePair<TMP_Text, Vector2>>();
                foreach (TMP_Text text in root.GetComponentsInChildren<TMP_Text>(false))
                {
                    if (string.IsNullOrWhiteSpace(text.text) || !IsVisible(text) || text.textInfo == null || text.textInfo.characterCount == 0)
                        continue;

                    Bounds b = text.textBounds;
                    float a = RectTransformUtility.WorldToScreenPoint(cam, text.rectTransform.TransformPoint(b.min)).x;
                    float c = RectTransformUtility.WorldToScreenPoint(cam, text.rectTransform.TransformPoint(b.max)).x;
                    var span = new Vector2(Mathf.Min(a, c), Mathf.Max(a, c));
                    if (text.transform.IsChildOf(content))
                        lines.Add(new KeyValuePair<TMP_Text, Vector2>(text, span));
                    else
                        hints.Add(new KeyValuePair<TMP_Text, Vector2>(text, span));
                }

                // The roll may be clipped above the hint (a RectMask2D on the roll with bottom
                // padding): then no line is ever drawn where the hint is, whatever its columns.
                RectMask2D rollMask = content.GetComponent<RectMask2D>();
                if (rollMask == null && content.parent != null)
                    rollMask = content.parent.GetComponentInParent<RectMask2D>();
                float clipBottom = float.NaN;
                if (rollMask != null && rollMask.isActiveAndEnabled)
                {
                    var mc = new Vector3[4];
                    RectTransform maskRect = rollMask.rectTransform;
                    maskRect.GetWorldCorners(mc);
                    Vector3 bottom = mc[0] + maskRect.up * (rollMask.padding.y * maskRect.lossyScale.y);
                    clipBottom = RectTransformUtility.WorldToScreenPoint(cam, bottom).y;
                }

                foreach (KeyValuePair<TMP_Text, Vector2> hint in hints)
                {
                    if (!float.IsNaN(clipBottom) && !hint.Key.transform.IsChildOf(content))
                    {
                        Bounds hb = hint.Key.textBounds;
                        float top = Mathf.Max(
                            RectTransformUtility.WorldToScreenPoint(cam, hint.Key.rectTransform.TransformPoint(hb.max)).y,
                            RectTransformUtility.WorldToScreenPoint(cam, hint.Key.rectTransform.TransformPoint(hb.min)).y);
                        if (top <= clipBottom + 0.5f)
                        {
                            Note("OK", $"Credits at {width} px: the roll is clipped at y {clipBottom:0} (from the bottom), above " +
                                       $"'{Short(hint.Key.text)}' (top y {top:0}, {hint.Key.textInfo.lineCount} line(s)); no line can cross it");
                            continue;
                        }
                    }

                    int crossing = 0;
                    var examples = new List<string>();
                    foreach (KeyValuePair<TMP_Text, Vector2> line in lines)
                    {
                        float overlap = Mathf.Min(hint.Value.y, line.Value.y) - Mathf.Max(hint.Value.x, line.Value.x);
                        if (overlap <= 0f)
                            continue;

                        crossing++;
                        if (examples.Count < 4)
                            examples.Add($"'{Short(line.Key.text)}' ({overlap:0} px)");
                    }

                    string lineCount = $"{hint.Key.textInfo.lineCount} line(s)";
                    if (crossing > 0)
                        fit.Add($"{PathOf(hint.Key.transform)} '{Short(hint.Key.text)}' ({lineCount}, x {hint.Value.x:0}..{hint.Value.y:0} of {width}): " +
                                $"{crossing} of {lines.Count} credits line(s) roll through it - {string.Join(", ", examples)}");
                    else
                        Note("OK", $"Credits at {width} px: no line of {lines.Count} reaches the columns of '{Short(hint.Key.text)}' ({lineCount}, x {hint.Value.x:0}..{hint.Value.y:0})");
                }
            }
        }

        // A label inside a scroll view that is scrolled out of sight is not on the screen.
        private static bool IsUnmasked(TMP_Text text)
        {
            RectMask2D mask = text.GetComponentInParent<RectMask2D>();
            if (mask == null)
                return true;

            Vector3[] corners = new Vector3[4];
            text.rectTransform.GetWorldCorners(corners);
            Vector3[] maskCorners = new Vector3[4];
            mask.rectTransform.GetWorldCorners(maskCorners);
            var maskRect = Rect.MinMaxRect(maskCorners[0].x, maskCorners[0].y, maskCorners[2].x, maskCorners[2].y);
            var textRect = Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y);
            return maskRect.Overlaps(textRect);
        }

        private static Color32[] ReadBack(RenderTexture rt)
        {
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = rt;
            var texture = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            texture.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            texture.Apply();
            RenderTexture.active = previous;
            Color32[] pixels = texture.GetPixels32();
            Object.DestroyImmediate(texture);
            return pixels;
        }

        private static float[] _toLinear;

        /// <summary>
        /// UI over the room from the UI drawn over black and over white: per channel, the white
        /// shot minus the black one is how much of the room shows through, and the black shot is
        /// the UI's own (premultiplied) colour. Worked in linear when the project renders in linear.
        /// </summary>
        private static Color32[] Matte(Color32[] world, Color32[] black, Color32[] white, Color32[] black0, Color32[] white0)
        {
            bool linear = PlayerSettings.colorSpace == ColorSpace.Linear;
            if (_toLinear == null)
            {
                _toLinear = new float[256];
                for (int i = 0; i < 256; i++)
                    _toLinear[i] = Mathf.GammaToLinearSpace(i / 255f);
            }

            var result = new Color32[world.Length];
            for (int i = 0; i < world.Length; i++)
            {
                result[i] = new Color32(
                    Channel(world[i].r, black[i].r, white[i].r, black0[i].r, white0[i].r, linear),
                    Channel(world[i].g, black[i].g, white[i].g, black0[i].g, white0[i].g, linear),
                    Channel(world[i].b, black[i].b, white[i].b, black0[i].b, white0[i].b, linear),
                    255);
            }

            return result;
        }

        /// <summary>
        /// One channel of the UI over the world. b/wh: the UI rendered over black/white; b0/wh0: the
        /// same camera with no UI, so whatever the pipeline does to an empty frame is divided out
        /// (with a clean camera b0 = 0 and wh0 = 255, and this is the plain two-background matte).
        /// </summary>
        private static byte Channel(byte w, byte b, byte wh, byte b0, byte wh0, bool linear)
        {
            if (b == wh)
                return b; // fully covered by UI

            if (!linear)
            {
                int span = wh0 - b0;
                if (span < 8)
                    return b;

                int through = Mathf.Clamp((wh - b) * 255 / span, 0, 255);
                int colour = Mathf.Max(0, b - b0 * through / 255);
                return (byte)Mathf.Clamp(colour + w * through / 255, 0, 255);
            }

            float bl = _toLinear[b];
            float bl0 = _toLinear[b0];
            float k = _toLinear[wh0] - bl0;
            if (k < 0.02f)
                return b;

            float transmit = Mathf.Clamp01((_toLinear[wh] - bl) / k);
            float colourLinear = Mathf.Max(0f, bl - bl0 * transmit);
            float value = colourLinear + _toLinear[w] * transmit;
            return (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.LinearToGammaSpace(Mathf.Clamp01(value)) * 255f), 0, 255);
        }

        /// <summary>Says once per run when the capture camera does not see an empty frame as black and white.</summary>
        private static void NoteCaptureBase(Color32[] black0, Color32[] white0)
        {
            if (SessionState.GetBool(K + "CaptureBaseNoted", false))
                return;

            double sumB = 0, sumW = 0;
            int step = Math.Max(1, black0.Length / 4096);
            int n = 0;
            for (int i = 0; i < black0.Length; i += step)
            {
                sumB += (black0[i].r + black0[i].g + black0[i].b) / 3.0;
                sumW += (white0[i].r + white0[i].g + white0[i].b) / 3.0;
                n++;
            }

            double meanB = sumB / Math.Max(1, n);
            double meanW = sumW / Math.Max(1, n);
            if (meanB > 2.0 || meanW < 253.0)
            {
                SessionState.SetBool(K + "CaptureBaseNoted", true);
                Note("INFO", $"The UI capture camera turns an empty frame into black {meanB:0.0} / white {meanW:0.0} of 255 " +
                             "(a renderer feature runs on it); shots with UI are corrected for it.");
            }
        }

        private static string Sanitize(string name)
        {
            var chars = (name ?? "shot").Select(c => char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_').ToArray();
            return new string(chars);
        }
    }
}
