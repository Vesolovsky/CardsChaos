# Gamepad support — handoff

Working notes for continuing the controller-support work in a fresh session.
Full design spec: https://claude.ai/code/artifact/cc2472f7-8582-4973-915b-81f4bcfe13e8

## Ground rules agreed with the user

- **Keyboard and mouse must not regress.** The game is late in development. Every change is
  measured against "does this alter KBM behaviour" first.
- **No cursor on a pad.** The room is aimed with a screen-centre crosshair; the album keeps a
  pointer that jumps between anchors rather than moving freely.
- User writes prefabs, Claude writes code and `[SerializeField]`s. Keep manual wiring minimal.
- User's terminology: "lewy/prawy trigger" means the analog **sticks**; "LT/RT" the triggers.
- Windows is set to a **Polish locale** — see the culture trap below.

## State: what is done

Phases 0-3 and 5 of the plan are implemented; phase 4 (rebinding model + Gamepad settings tab)
is implemented in code, and the prefab side is the user's outstanding task.

| Area | State |
|---|---|
| Device scheme detection, aim source, Back action, "selected looks hovered" | done |
| Room: movement, camera, crosshair, all actions, card close-up, letters, rumble | done |
| Menus: main menu, pause, credits, popups, splash, upgrades, auto-scroll, stick scroll | done |
| Album: anchor cursor, card carrying, pages, categories on right stick | done |
| Rebinding model (per-scheme) + Gamepad tab logic | code done, prefab pending |
| Glyphs | done, driven by an authored asset |

## Key architecture

- `ActiveInputScheme` (static) — the one answer to "what is the player holding". Driven by
  `InputSchemeDriver` on the project context. Static on purpose: read by plain prefab components
  that no container instantiates, following the existing `PointerWarp` precedent.
- `AimPoint` (static) — cursor on KBM, screen centre on a pad. `IsOverUi()` is always false on a
  pad, deliberately: a mouse parked over a HUD button must not block pickups.
- `WorldInteractionLock.RoomIsLive` (static mirror) — "the player is in the room with nothing over
  it". Gates the crosshair and the UI focus keeper.
- `GamepadUiNavigator` — keeps a menu selection alive, scrolls lists to follow it, right stick
  scrolls freely and trims a focused slider. Bound per scene (needs that scene's input asset).
  Stands down in the room via `RoomIsLive`, and while the album suspends it.
- `GamepadFocusIgnore` — marker; the HUD adds it to itself from code so the focus keeper never
  lands on a HUD button.
- `IGamepadFocusVisual` — selection does **not** bubble in Unity while pointer events do, so a
  highlight authored around a control (a slider's row) never hears about focus. The navigator walks
  the ancestor chain and calls this. `PointerHoverHighlight` and `HoverScaleEffect` implement it.
- `AlbumGamepadCursor` — drives the album's existing drag controller through the same
  begin/move/end calls a mouse makes, with a discrete anchor focus. No virtual mouse device.
- `Rumble` + `GameplayRumbleHooks` — project-wide rumble service and the one place that turns room
  events into buzzes.

## Traps already hit — do not repeat these

1. **Culture and TMP tags.** TMP's tag parser takes `.` as the decimal separator and treats `,` as
   the *end* of the number. On a Polish locale `0.3f.ToString()` gives `"0,3"` and TMP silently
   reads `0`. Every number written into a tag must go through
   `GamepadGlyphs.Number()` (InvariantCulture). Symptom was "only 0, 1 and -1 do anything".
2. **PowerShell `$P` and `$p` are the same variable.** Shadowing a path variable inside a loop
   wrote a prefab copy to a garbage filename in the repo root. Use distinct names.
3. **Atlas order is not sprite order.** Two attempts mapped bindings onto glyph sheets by position
   in the atlas and both showed the wrong buttons. The mapping is now authored by dragging the
   sprite in - see `InputGlyphSettings` - and resolved by the sprite's own name.
4. **`TMP_SpriteAsset` wipes itself.** `Awake()` runs a legacy migration when `m_Version` is empty,
   clearing both tables. Any sprite asset built from code must stamp the version first.
5. **Selection is invisible by default.** Unity's `selectedColor` on this project's prefabs is
   Unity's own near-white default while `highlightedColor` is the skinned gold - so gamepad focus
   was working and looked like nothing was happening. Dropdown options are fixed at runtime by
   copying highlighted onto selected; elsewhere the highlight components handle it.
6. **`CanvasGroup.blocksRaycasts` is not "hidden".** The main menu turns it off across the card fan
   while dealing; reading that as hidden left a pad unable to select any card.
7. **`Scrollbar` implements `IMoveHandler`.** A focus landing on one makes up/down change its value
   instead of stepping off it. Scrollbars are refused by the focus keeper everywhere.
8. **Tap/hold on a shared button.** Back is a tap (pile/hand) and a hold (HUD labels) and also
   Cancel. The tap performs on *release*, by which time a panel closed with it has already handed
   the room back - so the tap is only honoured when the room was already the player's when the
   button went down, and the release frame is not a re-arming frame.

9. **Field order is not screen order.** The settings tabs are declared General, Video, Input,
   Audio, Gamepad but laid out General, Video, Keyboard, Gamepad, Audio. Stepping them by field
   order made the shoulder buttons jump about the strip, and because the mismatch was at the end,
   the last tab read as unreachable. Tab order is now read off the hierarchy - siblings, left to
   right - so re-ordering the strip in the prefab needs no code change.

## Outstanding

1. **Gamepad tab in `SettingsView.prefab`** — the only significant piece left. Code is ready and
   waits on these serialized fields: `gamepadTab`, `gamepadKeyBindEntries` (18 rows from
   `KeyBind.prefab`), `gamepadSensitivitySlider`, `gamepadDeadzoneSlider`, `invertGamepadXToggle`,
   `invertGamepadYToggle`, `vibrationToggle`, `gamepadResetButton`. Slider ranges are set from code.
   The 18 action names are in `GameInputActions.GamepadRebindableActionNames`.
2. **Glyph sprites** — `InputGlyphSettings.asset` has 152 rows with paths and text fallbacks. The
   user has filled Xbox and Keyboard & Mouse; PlayStation (18 rows) and the two named gesture
   glyphs (`RMBRotate`, `MouseWheelUpDown`) are still empty. Empty rows fall back to text.
3. **Glyph placement** — the atlases are sliced with a centre pivot, which makes TMP draw each icon
   half its width to the left and astride the baseline. Compensated by `VerticalOffset` (0.3) and
   `HorizontalOffset` (0.5) on the settings asset. The clean fix is re-slicing with
   `Pivot: Custom, X = 0, Y = 0.8` and rebuilding the sprite assets; sprite names survive, so the
   authored mapping survives with them.
4. **HUD labels clip glyphs** — every TMP field in the HUD prefab is `Overflow: Truncate` and there
   are 8 `RectMask2D` in it. Told the user: switch to `Overflow`, turn off `Auto Size` on the four
   that have it, and widen the mask or the slider rect where one still clips.
5. **Never verified in play.** Claude cannot run Unity. Everything compiles clean; the album cursor
   and the settings navigation are the pieces most likely to need tuning.

## Late changes in the first session

- Album paging labels keep their glyph permanently (`AlbumPageKeyHint.keepKeyShown`, on by
  default). The code still runs because the binding can change and is a different picture per
  device; it just writes it once instead of typing it on and off.
- The rebinding list shows glyphs (`InputRebindDraft.GetDisplay` goes through `GamepadGlyphs`,
  `KeyBindEntry` writes through `GlyphText`). This reverses an earlier decision to keep that list
  as text - the user was right that comparing a picture to a picture is easier.
- Rumble was wired correctly all along but tuned as if the pad answered instantly: a quarter power
  for fifty milliseconds, decaying from the first frame, moved no motor at all. Patterns are now
  stronger and longer and hold at full for the first 60% of their length.
- Mouse sensitivity, invert X/Y and wheel sensitivity moved onto the Input tab (shown as
  "Keyboard"). Only the reset needed code: `ResetInput` now covers them, `ResetGeneral` no longer
  does. Field names in code are unchanged so no references were lost.
- The pad settings rows gained value labels, which they had been missing while every other row in
  the screen had one.
- `StepTab` walks the tab slots asking each whether it exists, rather than counting them. A count
  that is wrong does not break visibly - it silently steps over the last tab - which is exactly the
  bug that was reported. `ReportTabs()` warns once about any tab with no button assigned.

## Verifying a change

`dotnet build Assembly-CSharp.csproj` and `Assembly-CSharp-Editor.csproj` from the repo root both
compile against the Unity install. New files must be added to the `.csproj` by hand for that check
(Unity regenerates it, and it is gitignored). Four warnings are pre-existing: FogOfWar, vHierarchy,
Zenject, `ViewOpenedSMB`.

## Second session â€” three reported bugs

### 1. The confirmation popup could not be selected on a pad

`GamepadUiNavigator` works out what is in front by measuring: canvas sorting order first, then
position in the hierarchy. That is the right answer for one screen over another and the wrong
question for a popup. A popup is modal - while it is up, the screen behind it is not further back,
it is *not there* - and this one is instantiated under the same `DynamicViewsCanvas`, at the same
sorting order, as the screen that opened it. Measured, it ties; a tie leaves the selection sitting
on a control behind the popup, which is a pad with no way to press either button.

`GamepadModalFocus` (static, a stack, so a popup over a popup returns correctly) lets a screen say
so instead of being measured. `GamepadUiNavigator.IsUsable` refuses anything outside the claim, and
where the modal has nothing of its own to focus - a rebind prompt, which is a line of text and no
buttons - the selection is dropped rather than handed back to what is behind it. Claims are pruned
when the transform behind them dies, so a view torn down without unloading cannot lock the menus.

`ConfirmationPopupView` claims before its open animation and releases as it starts closing, and
picks its own first focus: the **decline** button wherever there is one, because these popups are
asked before something that cannot be taken back.

Because the rebind prompt now leaves nothing selected, the settings screen remembers the row it
belonged to (`KeyBindEntry.FocusTarget`) and hands the focus back afterwards. Without that the
focus keeper picks the screen up again from the top and walks the player back down to where they
already were.

### 2. The rebind prompt could not be cancelled on a pad

The capture was already set up to cancel through `<Gamepad>/start`; the prompt said "Press Escape",
which on the Gamepad tab is a button the player does not have. The text is now written per scheme
and draws the glyph, off the same constant the capture is configured from
(`InputRebindDraft.GamepadCancelPath`) so the two cannot drift.

Start, not B: whatever cancels a prompt cannot also be something the prompt might capture, and B is
an ordinary binding here - it opens the album by default. Start is the one pad button that is not
rebindable.

`SettingsView.Update` also reads that button directly while a capture is running. Deliberate belt
and braces: a rebind prompt is the only screen in the game with no button on it to press, so its
way out is not left one path wide.

### 3. A conflict was reported between two actions that share a button on purpose

Every action in the game lives in one map; which of them are awake at any moment is decided by the
code reading them, and the asset cannot say. So it is written down: `GameInputActions.ContextsOf`
gives each action the set of places it is read (Room, CloseUp, Album, Upgrades) and
`MayShareBinding` says two actions clash only where those sets overlap.

Three pairs on the pad are deliberate and were all being reported as clashes: InspectCard/FlipCard
(one opens the close-up, the other only works inside it), CardMagnet/AlbumPreviousPage and
SmartAlbumOpen/AlbumNextPage (a room skill against the open album). `CommitCandidate` follows the
same rule - without that, confirming an override would have unbound the innocent half of the pair,
and `Reset` on one of those rows was raising a conflict popup over its own default.

An action nobody has listed counts as live everywhere, so a newly added one conflicts with
everything until someone says otherwise.

Keyboard and mouse is unchanged by this in practice - no two KBM defaults share a key - but the
rule is the same one, so a player may now put Flip Card on a key the room uses for something else.

Also fixed while in there: a gamepad conflict popup looked the conflicting action up in the
*keyboard* row list and missed, showing the raw action name; and the button named in that popup is
drawn as a glyph now, matching the list the player is comparing it against.

### Not verified in play

Same caveat as the first session. None of this needs new prefab wiring.

### 1b. â€¦and the popup still could not be held (same session, second pass)

Claiming the focus was only half of it. The buttons were still on **automatic** navigation, and
automatic navigation searches the whole scene for the nearest control in the direction pushed - it
does not know a popup is a popup. From the inner button the other one is nearest and it works;
from the outer one the nearest thing that way is on the screen behind, so the stick walks off the
popup onto something the player cannot see. The focus keeper drags it back the same frame, and what
that sounds like is the hover cue firing over and over while nothing can be settled on. Reported
exactly that way: "works for a moment, then jumps somewhere I can't see".

`ConfirmationPopupView.LockNavigationToPopup` writes explicit navigation between its own buttons -
both horizontal directions pointing at the other one, so with two buttons it is a toggle whichever
way the stick goes, and no direction leads off the popup. This is the same thing `SettingsView`
already does for its tab contents, which is why that screen never leaked.

The lesson generalises: **a screen the pad can be inside needs explicit navigation.** The focus
keeper is a net under the problem, not a fix for it - undoing a bad move after the event system has
already made it is a fight, and a fight is audible.

While in there, the keeper's undo now prefers the control the player was already on rather than
restarting at the top of the screen, so any escape that does slip through moves them once instead
of twice.

## Third pass â€” album cursor and a lost hint

### The album cursor starts and returns on the pile

Two places, one idea: the pile is where the player's next move starts, so the pointer is put there
rather than left wherever the last one ended.

- **On opening**, `AlbumGamepadCursor` focuses the pile instead of clamping whatever index it was
  carrying from last time. With an empty hand that is the first slot, which is the only other thing
  worth being on.
- **After a card off the pile lands in a slot**, the pointer goes back to the pile, so the next card
  can be carried straight out without walking back across the page.

Deliberately narrow: only a card that came *off the pile*, and only when it went into **the slot it
belongs in**. There are three ways a drop can end and only one of them is a card the player is
finished with - a slot can refuse the card, and it can equally take one that does not belong there,
because the album lets a card be filed wrong and answers with a sound and a flinch rather than by
refusing. A wrongly filed card is one they will want to pick straight back up; a refused one leaves
them still holding it and still aiming. Both want the pointer left where it is.

`AlbumDragController.End` returns which of the three happened, because none of them can be told
apart from outside until the landing animation has run. The mouse path ignores the return value.

The focus index survives the rebuild that follows either way: the next `RebuildAnchors` finds the
same card object still on top and holds the focus on it, or finds it gone and clamps - and from
index zero both land on the pile.

A card close-up over the album does **not** re-snap anything: `CardAlbumView` returns early while
the inspector is open without deactivating the cursor, so closing a card leaves the player where
they were.

### Two HUD hints had been dropped from the prefab

`GameplayHudView.prefab` lost two entries from `HudHint.hints` during the first session's pass over
that list - `Id: 2` (CycleCards, "scroll to cycle through your cards") and `Id: 7`
(NewLetterArrived). Both are still raised from code, so each was a warning in the log and nothing on
screen; the letter one also took `GameplayRumbleHooks`' buzz with it.

Restored in place, in their original order. CycleCards keeps its old keyboard line and mouse-wheel
icon byte-for-byte and gains a pad line naming the two shoulder buttons through `{0}` and `{1}`
(`HandStepDown` = LB, `HandStepUp` = RB); on a pad `IconGamepad` is empty, so the picture of a mouse
wheel is dropped rather than shown to someone holding a controller.

Worth knowing when editing that list: the ids are stored as **numbers**, so the entries and
`HintId` are only lined up by position in the enum. Deleting an entry loses a hint silently - the
code goes on raising it and `HudHint.Show` logs a warning nobody reads in play.

## Fourth pass â€” the letter, and rumble nobody could feel

### A on the pad both turned the letter over and shut it

`LetterView`'s backdrop is a full-screen `Button` whose whole job is to close the letter when a
mouse clicks it. On a pad the focus keeper found it, and the one press that swaps the letter's font
- `LetterInspector` reads Flip Card directly, there being no cursor to put on the button that does
it - was also a press of Submit on the backdrop. Font changed and note shut, same frame.

Fixed with both halves of the same idea, because either alone leaves the other hole open: the view
adds `GamepadFocusIgnore` to itself, which keeps the focus off the note's own two controls, and
claims `GamepadModalFocus`, which keeps it off everything behind the note - where it would
otherwise go hunting next. A button lit up under an open letter, answering a press the player
thinks is turning a page, is the worse of the two bugs.

Worth generalising: **a screen the pad drives by reading actions directly, rather than by moving a
selection, has to say so in both directions.** The card close-up already had no buttons to find;
the letter did, and one of them was a trapdoor.

### Rumble

Two separate faults, reported together as "I only ever feel the pad when my hand is full".

**`RumbleId.CardFiled` was never played.** The id existed, the pattern existed, nothing called it.
Now played from `AlbumPageStrip.OnCardFiledCorrectly`, which was already subscribed to
`CardFiledCorrectly` for the page-completion celebration - and played *before* the page check, so
the card that closes a page gets the page's buzz instead. One pair of motors can only say one thing
at a time.

**The patterns were tuned against the theory rather than against a pad.** The first session raised
them once already and they were still too small. What settled it was which ones the player could
actually feel: Denied and HouseCollapse, and those two are exactly the ones whose *heavy* motor is
at 0.8 or above and which run for at least 0.18s. So that is the floor now. In particular
CardPicked had `low = 0.00` - the heavy motor was never asked to turn at all, which is why the one
event that happens constantly was the one nobody could feel. Denied and HouseCollapse are untouched,
being the two that already worked, and the ordering between all six is unchanged.

The lesson is the one the earlier comment was already half-way to: a rumble motor is a physical
thing with a stall threshold and a spin-up time, and the light motor alone cannot carry a buzz.

### Rumble â€” the whole list, and why picking a card up is silent

Every moment the pad is allowed to speak, as the code stands:

| When | Id | Site |
|---|---|---|
| A full hand refuses a card off a stack or out of the box | `Denied` | `CardInputController:218` |
| A full hand refuses a card off the floor | `Denied` | `CardInputController:250` |
| A card filed in a slot it does not belong in | `Denied` | `AlbumDragController.Settle` |
| An upgrade clicked with too few points | `Denied` | `UpgradesView.PlayInsufficientPointsShake` |
| A card filed in the slot it belongs in | `CardFiled` | `AlbumPageStrip.OnCardFiledCorrectly` |
| A whole page completed | `PageComplete` | `AlbumPageStrip.PlayCompletion` |
| A house of cards collapsing | `HouseCollapse` | `GameplayRumbleHooks` â† `CardHouse.Collapsed` |
| A letter or the closing card arriving | `Arrival` | `GameplayRumbleHooks` â† `HudHint` |

**Picking a card up is deliberately silent.** It is the most common thing in the game, and a buzz on
every one of them is the "controller that buzzes at everything" `RumbleId` exists to prevent. It was
originally authored barely-there for exactly that reason - no weight at all on the heavy motor -
which put it among the buzzes nobody could feel; raising it to where it *could* be felt is what made
it a nuisance, and there is no setting in between worth having. `RumbleId.CardPicked` is kept as an
entry with nothing playing it, because this list is the design and "a card coming up is silent, only
a card refused speaks" is worth being able to read.

Two things that look like bugs and are not:

- **Picking a card out of a house does buzz** - `CardHouse.OnMemberPickedUp` collapses the house and
  `HouseCollapse` is the loudest thing here. This is the "sometimes, when there are a lot of cards
  stacked" report; it is the house, not the pickup.
- **The card that completes a page gives one buzz, not two.** `CardFiled` is played first and
  `PageComplete` replaces it - one pair of motors can only say one thing at a time.

All four refusals share one id on purpose. They are one message - the game saying no to a move the
player has already committed to - and two refusals that felt different would read as two different
things having gone wrong. Sharing the id also means they cannot drift apart when either is tuned.

### Smart Album Open landed on the wrong page

Right set, one page too far. On the pad **Smart Album Open and Next Page are the same button** -
d-pad right - and that is on purpose: one is read in the room, the other in the album, and they are
never listening at once. Except across the moment one hands over to the other. The skill opened the
album and jumped to the page it had worked out; `CardAlbumView.Update` then ran later in that same
frame, found the album open, and `WasPressedThisFrame()` was *still true* for the press that had
opened it - so it paged straight off the spread the skill had just picked out.

`CardAlbumView` now ignores input entirely on the frame it opened (`_openedFrame`, stamped in
`OnIsOpenChanged` so every way in is covered). A frame rather than that one action, because the
pairing is not fixed: a player may re-bind either side onto the other, which the conflict check now
permits by design. Anything that opens the screen is spent by the time it is open.

The `else` that hands the pointer back had to become an explicit `else if (!IsOpen)` - left bare,
the new guard sent the opening frame down it and deactivated the album cursor on the very frame the
album took it.

**This is trap 8 again in a new place.** Both are the same shape: a button whose meaning changes at
the instant a screen opens or closes, read by both meanings on the frame it changes. Worth checking
for whenever an action moves the player between contexts.

### Skill audit on the pad

Every other skill is clean, and it is worth writing down why, because it is not one mechanism:

| Skill | Pad | Also | Why it is safe |
|---|---|---|---|
| Card Magnet | d-pad â† | Album previous page | `!_worldLock.IsLocked` - refuses in the album |
| Hand Sort | d-pad â†‘ | Album category previous | `ApplySkillGate` silences it in the album on a pad |
| Smart Album Open | d-pad â†’ | Album next page | as above, plus the opening-frame guard |
| Muscle Memory | d-pad â†“ | Album category next | `!_worldLock.IsLocked` |
| Levitate | Y | â€” | nothing shares it |

Skills are silenced wholesale in the upgrades screen (`UpgradesViewModel`) and the pause menu
(`PauseView`), both through `ISkillGate`. Smart Album Open is the only skill that *opens* anything,
so it is the only one with a hand-over frame to get wrong.

### Hand Sort no longer fires from inside a close-up

Noticed during that audit and then fixed on the user's call. Hand Sort is the one skill that looks
past the world lock, so that it keeps working inside the album where tidying the hand is half the
point of being there - and looking past the lock let it through the **close-ups** as well, which is
not the same thing. Inside one the player is reading a single card or a letter, and the hand
reshuffling behind it - possibly out from under the very card they are looking at - is not something
any press should do. On a keyboard that was a reach for `2`; on a pad it is d-pad up, under the
thumb.

`HandSortSkill.CanActivate` now asks `ICardInspector` and `ILetterInspector` directly, both
`[InjectOptional]`. Deliberately **not** through `ISkillGate`: that is one shared flag, and a
close-up opened inside the album would release the album's hold on it when it shut. Both inspectors
are bound on the same scene context as the skills (`CardsInstaller`, `LettersInstaller`,
`UpgradesInstaller`) and neither depends on skills, so there is no cycle.

This changes keyboard behaviour too, on purpose - the rule is about what the player is looking at,
not what they are holding it with.

Still open, and much narrower: the **album's own** card close-up. It lives in the album's view
sub-container, so a scene-level skill cannot see it; on a pad the album's `ApplySkillGate` already
covers it, on a keyboard `2` still sorts there. Reaching it would need a cross-view channel like
`IAlbumFocusRequest`.
