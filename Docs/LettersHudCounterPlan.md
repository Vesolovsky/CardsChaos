# Letters counter on the HUD + letters archive view — implementation plan

Written 2026-10-05, branch `save-slots-discovery-mode`. Nothing is implemented yet; this is the
handoff from the mapping pass so the work can start at the first edit instead of at a re-read of the
codebase.

## Why this feature exists

The letters feature has no feedback of any kind. Nothing in the game says letters exist, how many
there are, or that one is waiting. Steam global stats (pulled 2026-10-05): `THE_COLLECTOR` 50.0 %,
`LETTERS_ALL` ("Dear reader") 18.8 %. Filing the endgame card requires 2000/2000 and picking that card
up, which is exactly when the certificate is enqueued — so **every one of that 50 % had the certificate
put in their queue**, and ~62 % of everyone who finished the game still misses at least one letter.

Two findings from the analysis that bound the design:

* **The arrival queue is not broken.** `GameSave.PendingLetters` is persisted (`GameSaveService.cs:92`)
  and copied by `Clone()` (`:161-163`); on load `LetterAppearanceService.WhenLoaded` calls
  `ShowHead(announce: false)` (`:128`), which `SetActive(true)`s the head, and `SlideInOnEnable.OnEnable`
  replays the 50 cm glide every time. A returning player's queued letter **is** in the room and
  clickable. What is missing is any mention of it — the restore path deliberately skips the hint.
* **One letter can be permanently missed.** `EvaluateStateTriggers` (`:210-232`) has cases for
  `CorrectlyPlacedReached` and `SetCompleted` only — no `SkillFirstUse`. The four thresholds and
  UniqueWands re-derive from save state on every load; `TheGranCollector_WasThatMagic` exists solely as
  a live `ISkillService.Activated` event (`:142`, trigger `Skills: 0000000003000000` = CardMagnet + Levitate).
  A player who never fires either never gets it and cannot recover. Not fixed here — see "Not in scope".

## Decisions

| | |
|---|---|
| HUD element | New sibling of `HandCardsAmountPanel` under `Visual`, top-right. Icon + `N/13`. |
| Clickable | Raycast target on the **90×90 icon only** (the `AlbumPanel` precedent), never the 200×76 panel. |
| Denominator | **13**, i.e. `LetterId` minus the certificate. `206692` has `certificate: 1` and an **empty body** — it is not a readable letter, and in the denominator the counter could never reach N/N before the endgame. Accept that the counter and the achievement disagree by one; that is what the album already does with `CountsTowardCollection = false`. |
| Archive view | Spawned on demand from the HUD view (`SceneViewsService` is already a protected field on `View<T>`), parented to `DynamicViewsCanvas`, closed through an `Action OnClosed` in its init data. **No `GameplayScene.unity` edit, no `IGameplayPanels` member, no `LettersInstaller` edit.** |
| Rows | All 13 listed. Read ones open the letter; unread ones are locked placeholders, so the player sees that they exist and how many are left. |
| Row labels | Author name + a body snippet, both already localized. **There are no letter titles anywhere in the project** — authoring 13 titles × 13 languages is not worth it. |
| Juicy animation | Punch on the counter when the number changes; a stronger attention pulse when a letter has just been read and dismissed. |
| Keybind | None. Click only, per the minimal-keybinds rule. `L`, `J`, `K` are free on keyboard; the pad has nothing left. |
| Save | Untouched. `CollectedLetters` already holds everything, and `AchievementTracker.EvaluateLetters` re-runs on every load, so the feature is pure UI. |

## The one fact that makes the archive possible

`LetterViewModelInitData` (`Views/Letter/LetterViewModel.cs:12-31`) is world-free:

```csharp
public LetterViewModelInitData(string body, string signature, TMP_FontAsset font,
    bool isCertificate, Action closeRequested)
```

No `Letter`, no `LetterId`, no lock. So the archive can drive the existing `LetterView` with plain
strings. The text itself is a `[TextArea] private string body` serialized on the `Letter` component **in
the scene**; `Letter.Collect()` is only `gameObject.SetActive(false)` and nothing is ever destroyed, so
read letters survive as inactive objects. Enumerate them with

```csharp
foreach (Letter letter in UnityEngine.Object.FindObjectsByType<Letter>(
             FindObjectsInactive.Include, FindObjectsSortMode.None))
```

the two-argument `Include` form — the precedent is `LetterAppearanceService.FindLetter` (`:329-343`).
**Do not copy `LetterCollection.cs:87`**, which uses the single-argument form and therefore excludes
inactive objects, i.e. excludes precisely the letters the player wants to re-read. Build the init data by
replicating `LetterInspector.TryOpen:105-122` minus the world half, and keep the
`LocalizedFonts.Handwriting()` override — AlexBrush has no kana or hanzi.

**Never route re-reading through `ILetterInspector.TryOpen`.** It calls `MarkCollected`, then
`Collect()`, then `_worldLock.Acquire`. Pointed at an unread letter it would mark it read and fire
`Collected` → `EvaluateLetters` → a Steam achievement the player never earned, which cannot be taken
back. The archive view model must be read-only: `IsCollected` yes, `MarkCollected` never.

## File-by-file

`[CODE]` = written in text. `[UNITY]` = Inspector work for the developer.

### Phase 0 — art (blocks the prefab)

1. `[UNITY]` `Views/GameplayHud/Art/LetterIcon.png`, ~90 px envelope, authored white (the Image tints
   it). Importer settings copied from `CardsIcon.png.meta`: textureType 8, spriteMode 1,
   spritePixelsToUnits 100, alphaIsTransparency 1, sRGBTexture 1, enableMipMap 1, maxTextureSize 2048,
   filterMode 1, textureCompression 1. No suitable sprite exists today — `Art/scroll.png` is a
   mouse-wheel glyph, and `Views/Letter/Art/Letter.png` is full-page artwork.

### Phase 1 — the HUD counter (independently valuable, ships alone)

2. `[CODE]` **NEW** `Views/GameplayHud/HudLetterCounter.cs` — namespace
   `Vesolovsky.Game.Views.GameplayHud`, `[AddComponentMenu("CardsChaos/HUD/Hud Letter Counter")]`,
   `: MonoBehaviour`. Mirror `HudHandCounter.cs` for the punch and `HudPanelButton.cs:52-86` for the
   hover label. Serialized: `TMP_Text text`, `RectTransform target`, `VButton button`,
   `HudSlideLabel label`, `string labelFormat = "Letters {0}"`, punch (0.12,0.12,0 / 0.3 / 3),
   attention pulse. API: `SetCounts(int read, int total)`, `Initialize(Action onClick, string keyDisplay)`,
   `SetLabelRevealed(bool)`, `PlayPunch()`, `PlayAttention()`. Mark the `Tween` fields
   `[NonSerialized]` — follow `HudHint.cs:164-168`, **not** `HudHandCounter`, which omits it.
3. `[CODE]` **EDIT** `Views/GameplayHud/IGameplayHudViewModel.cs` — add `int LettersRead`,
   `int LettersTotal`, `event Action LettersChanged`, `event Action LettersAttentionRequested`,
   `void OpenLetterArchive()` beside `ToggleAlbum`/`ToggleUpgrades` (L54-58), each with prose `///`.
4. `[CODE]` **EDIT** `Views/GameplayHud/GameplayHudViewModel.cs` — add `[InjectOptional] ILetterCollection letters`
   and `[InjectOptional] ILetterInspector inspector` to the 9-parameter ctor **after**
   `[InjectOptional] IGameplayPanels panels` (L59); subscribe `Collected`, unsubscribe in `Dispose`
   (L145) before `base.Dispose()`. Count with the established idiom
   (`AchievementTracker.EvaluateLetters:265-268`): `foreach (LetterId id in (LetterId[])Enum.GetValues(typeof(LetterId)))`,
   skipping the certificate.
5. `[CODE]` **EDIT** `Views/GameplayHud/GameplayHudView.cs` — `[Header("Letters")] [SerializeField] private HudLetterCounter letterCounter;`
   after L33; `Initialize(...)` in `InitialViewSetup` after the `upgradesButton` block (**this file calls
   `base.InitialViewSetup` FIRST**, unlike `LetterView`); `RefreshLetters(bool punch)` mirroring
   `RefreshCounts` (L257-270) with `_shownLettersRead`/`_shownLettersTotal` beside L48-49;
   `SetLabelRevealed` in `TickLabelReveal` (L178-180); unsubscribe in `OnDestroy` (L272).
6. `[UNITY]` `GameplayHudView.prefab` (guid `156a546369e04c442bdd0dd84f143b14`) — new
   `LettersAmountPanel` as child **index 1** of `Visual` (tr `3270610068833373604`, i.e. right after
   `HandCardsAmountPanel`). Copy `HandCardsAmountPanel` wholesale: anchors {1,1}/{1,1}, pivot {1,1},
   sizeDelta {200, 76.3535}, anchoredPosition **{-20, -106.35}**. Text child = copy of
   `HandCardsAmountText` (Montserrat-Regular SDF `8e92c7fba3789a94aa2b6203e9d4a3bf`, size 35,
   Center(2)/Middle(512), colour 0.6/0.50980395/0.43529412, characterSpacing 4.96, **plus its
   `LocalizeTMPFontStyleEvent` keyed `ID_Font_Body`**), `m_text "0/13"`, **`m_overflowMode 0` (Overflow),
   not Truncate** — HUD labels currently clip glyphs. Icon child = copy of `CardsIcon` (90×90, +15°,
   anchoredPosition {15,-12}, same tint) with the new sprite and **`m_RaycastTarget 1`**. `VButton` on
   the panel root, `m_TargetGraphic` = the icon's Image, the `AlbumPanel` colour block,
   `clickBlockTimeMS 500`. Do **not** add `GamepadFocusIgnore` — the view adds it at runtime. Then wire
   `letterCounter` on the `GameplayHudView` component (`3715088213269844530`).
7. `[CODE]` **EDIT** `Docs/LocalizationTranslations.csv` — one 14-cell row per new word string, header
   order `Key,English,zh,ja,pl,de,fr,es,it,nl,tr,pt-PT,pt-BR,ru`. Phase 1 needs only the hover label.
   The bare `"3/13"` needs **no row** (`LocalizationScanRules.NumericOnly` classifies it `Numeric`).
8. `[UNITY]` `Tools/Localization/10a - Import New Keys Only`. **Never `10 - Import Translations`** — it
   overwrites all 12 languages for every key in the file.

### Phase 2 — the archive view

9-14. `[CODE]` **NEW** under `Views/LetterArchive/`: `ILetterArchiveViewModel.cs`,
   `LetterArchiveViewModel.cs` (holds `LetterArchiveViewModelInitData : IViewModelInitData` with get/set
   props + `Action OnClosed`, SaveSlots style, and a `LetterArchiveEntry` of
   `{ LetterId Id, string Author, string Snippet, bool IsRead }`), `LetterArchiveRow.cs`,
   `LetterArchiveView.cs`, `LetterArchiveViewDefinition.cs`, `LetterArchiveViewInstaller.cs`.
   `Views/SaveSlots/` is the most recent view anybody authored and the best template.
   Two usings that are easy to miss: the definition needs **both** `using Vesolovsky.Core.UISystem;`
   and `using Vesolovsky.Game.UISystem;` (`ViewName` is in `Vesolovsky.Game.UISystem`); the installer
   needs `using Vesolovsky.Core.UISystem.Animations;` for `IViewAnimation`.
15. `[CODE]` **EDIT** `Core/UISystem/ViewName.cs` — append `LetterArchive = <fresh 6 digits>,` after
   `SaveSlots = 731952,`. Taken: 155686, 825724, 696473, 550470, 300508, 444784, 305290, 643611,
   218004, 731952.
16. `[CODE]` **EDIT** `Core/UISystem/ViewDefaultDefinitionFactory.cs` — a case in **both** switches
   (after L41 and after L84). Miss one and the view silently `Debug.Log`s and returns null.
17. `[UNITY]` **NEW PREFAB** `Views/LetterArchive/LetterArchiveView.prefab` from
   `ViewPrototype.prefab` (guid `eae85070e5c2d8f4eb7e2917f6793987`). Root: `GameObjectContext` (installer
   in `_monoInstallers`) + `ContextInitializator` + `Canvas` + `GraphicRaycaster` + view + installer.
   Child literally named `Root` with `ViewTweenAnimation` (`a91ec78f368aa454987e56c6b0b666b6`);
   grandchild `Visual` with `CanvasGroup` + `ViewFadeTween` (**`93e24ffaf167a12438dda0a34b8e0f45`**);
   full-screen `Darkening` with the backdrop button **outside** the frame; a `Frame` carrying
   `AspectFrame` (leave 16/9, and do not hand-set its anchors — `Fit()` overwrites them).
   Hand-writing this YAML is not worth it: `GameObjectContext._monoInstallers` is a reflected private
   field and `SerializableInterface<IViewTween>` carries `references.RefIds`; both fail silently.
18. `[UNITY]` Tick Addressable on the prefab, address `LetterArchiveView` (group `Views`, guid
   `fe580f989f6cb0046bf7405f43109311`). Let Unity write the entry.
19. `[CODE]` **EDIT** `Docs/LocalizationTranslations.csv` — rows for the archive's words.
20. `[UNITY]` `10a - Import New Keys Only`, then `Tools/Localization/11 - Wire Static Labels`. Without
   the second step CJK renders as boxes even though the translation is present.
21. `[UNITY]` Addressables → Build → New Build → Default Build Script before any player build.
   `m_BuildAddressablesWithPlayerBuild: 0` defers to an EditorPrefs value not in the repo, so assume
   manual. A new view that works in the editor and loads as null in the player is the classic way this
   ships broken.
22. `[CODE]` Add the new `.cs` files to `Assembly-CSharp.csproj`, then `dotnet build` both csprojs.
   Four warnings are pre-existing (FogOfWar, vHierarchy, Zenject, ViewOpenedSMB).

## Risks to honour while writing the code

* **R1 false achievement unlocks** — archive is read-only; put that sentence in the class doc.
* **R2 spoilers** — `FindObjectsInactive.Include` returns the letters that have not arrived yet, bodies
  and all. Filter on `IsCollected` for the text.
* **R3 blocked floor** — a raycast target over the top-right corner stops card pickups under it
  (`AimPoint.IsOverUi` → `CardInputController.cs:156-167`). Keep it to the 90×90 icon.
* **R4 dead click** — the HUD is the first Canvas child and nothing hides it when a panel opens.
  Refuse to open while `IWorldInteractionLock.IsLocked` (`UpgradesViewModel.Open:111-112`) **and** dim
  or hide the element while the lock is held, so the dead click never happens.
* **R5 leaked gamepad claim** — `GamepadModalFocus.Claim` in `Show`, `Release` in **both** `Hide` and
  `OnDestroy`, in the archive and in any nested `LetterView`. Get it wrong and nothing in any menu can
  be selected again until restart, with nothing in the log.
* **R6 gamepad reachability** — the HUD is `GamepadFocusIgnore`d by design, so the pad cannot reach the
  button, and no pad button is free (Y already double-duties Levitate and the uncommitted
  `AlbumCategoryMove`). **Unresolved.** Options: a pad-only entry point inside the album, or accept
  mouse-only for the archive while the counter itself stays informative on both.
* **R11 `0 / 13` on the first frames** — `CollectedLetters` is null until the save loads and
  `IsCollected` returns false in that window, so the number jumps. That jump must not get the punch.
* **R12** — the scene walk belongs in the archive view model's `Initialize`, never in `Update` and never
  in the HUD counter (which needs only `ILetterCollection` + the enum).

## Not in scope, decided deliberately

No `GameSave` / `ISaveContributor` / migration change. No `AchievementTracker` or `AchievementId`
change. No `LettersInstaller` or `UpgradesInstaller` binding. No `IGameplayPanels` member. No
`GameplayScene.unity` edit. No `HintId` entry. No input-action change. No fix to `LetterCollection.cs:87`
(it runs before anything is collected, so it is correct today, and changing load-time behaviour on a
live game for a cosmetic warning is not worth it).

Separately worth doing, but not part of this feature: the missing `SkillFirstUse` catch-up in
`EvaluateStateTriggers` (add a case that enqueues when the player *owns* CardMagnet or Levitate —
`IsUnlocked` already exists at `SkillService.cs:109`; retroactive, closes the only unrecoverable
letter), and re-raising `HintId.NewLetterArrived` on load when the queue is non-empty.
