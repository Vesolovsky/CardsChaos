using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using CardsChaos.Cards;
using CardsChaos.Cards.Album;
using UnityEngine;
using Vesolovsky.Core.Services;
using Vesolovsky.Core.Services.Save;
using Vesolovsky.Game.Services.Album;
using Vesolovsky.Game.Services.Skills;
using Vesolovsky.Game.Upgrades;
using Zenject;

namespace Vesolovsky.Game.Services.Save
{
    /// <summary>
    /// Bridges the live room and the save. On load it rebuilds the world from the save - player
    /// pose, cards in hand, cards on the floor, skill cooldowns - and as a save contributor it
    /// writes that same state back just before every write.
    ///
    /// Cards are authored into the scene, so a fresh load starts with every copy resting in its
    /// authored place. Apply reshapes that starting point into the saved one: equal set-and-number
    /// cards live in per-identity pools, so duplicates are consumed as separate physical instances
    /// rather than collapsing in a dictionary. Container membership is restored explicitly.
    /// </summary>
    public class WorldSaveService : IInitializable, ITickable, IDisposable, ISaveContributor
    {
        // Below these a frame's drift is not worth marking the save dirty for.
        private const float MoveEpsilonSqr = 0.0001f;
        private const float TurnEpsilonDegrees = 0.5f;

        // Revision zero is the shipped legacy layout. It is deliberately accepted below so saves
        // from 0.2/0.3 can be repaired. If authored duplicate identities ever move, bump this and
        // add an explicit reconciliation path instead of applying the old multiplicities blindly.
        private const int CurrentCardInventoryRevision = 1;

        private readonly ISaveService<GameSave> _saveService;
        private readonly ISaveCoordinator _saveCoordinator;
        private readonly ICameraService _cameraService;
        private readonly ICameraHeading _cameraHeading;
        private readonly CardHand _hand;
        private readonly ICardCatalog _catalog;
        private readonly ICardFactory _cardFactory;
        private readonly ISkillService _skills;

        private readonly CancellationTokenSource _applyCts = new CancellationTokenSource();

        private Vector3 _lastMarkedPosition;
        private Quaternion _lastMarkedRotation = Quaternion.identity;

        // False until the loaded room has been applied. Guards capture and movement-dirtiness so
        // neither runs while the live scene is still the authored starting state.
        private bool _worldReady;

        // Cards the restore destroyed for the album this frame. Destroy only lands at the end of the
        // frame, so until then they still read as live cards lying in the room, and the clearance
        // pass must neither move them nor stack anything on them.
        private readonly HashSet<Card> _filedOnLoad = new HashSet<Card>();

        [Inject]
        public WorldSaveService(
            ISaveService<GameSave> saveService,
            ISaveCoordinator saveCoordinator,
            ICameraService cameraService,
            ICameraHeading cameraHeading,
            CardHand hand,
            ICardCatalog catalog,
            ICardFactory cardFactory,
            [InjectOptional] ISkillService skills)
        {
            _saveService = saveService;
            _saveCoordinator = saveCoordinator;
            _cameraService = cameraService;
            _cameraHeading = cameraHeading;
            _hand = hand;
            _catalog = catalog;
            _cardFactory = cardFactory;
            _skills = skills;
        }

        public void Initialize()
        {
            _saveCoordinator.AddContributor(this);

            if (_hand != null)
                _hand.Changed += OnHandChanged;

            // The save loads asynchronously (GameSaveService is an IAsyncInitializable) and is not
            // in yet at Zenject init time - CurrentSave is still null. Reading it here would apply
            // nothing and leave the authored scene, so defer the apply until the save has landed,
            // the same lazy-read-after-load rule CollectionProgress and LocalCardAlbum follow.
            ApplyWhenLoaded(_applyCts.Token).Forget(OnApplyFailed);
        }

        public void Dispose()
        {
            _applyCts.Cancel();
            _applyCts.Dispose();

            _saveCoordinator?.RemoveContributor(this);

            if (_hand != null)
                _hand.Changed -= OnHandChanged;
        }

        private async UniTask ApplyWhenLoaded(CancellationToken token)
        {
            bool canceled = await UniTask
                .WaitUntil(() => _saveService?.CurrentSave != null, cancellationToken: token)
                .SuppressCancellationThrow();

            if (canceled)
                return;

            GameSave save = _saveService.CurrentSave;
            WorldApplyResult worldResult = default;

            // Runs after the camera controllers' own Initialize (execution order -20), so the saved
            // pose is the final word over the authored one. By now the authored cards have started
            // and frozen themselves; apply repositions and repurposes them from there.
            if (save.World != null)
            {
                worldResult = ApplyWorld(save.World, save.Album);
                SettleHouses();
                TryApplyPlayerPose(worldResult.World);
            }

            // Arriving through a portal beats both the saved pose and the authored one: the player
            // steps out of the portal, not into wherever they last stood here. Outside the block
            // above because the first visit to a level has no saved room yet.
            TryApplyArrival();

            // Outside the block above on purpose: a new game has no saved room, but its authored
            // cards can still lie where a piece of furniture now stands.
            int cleared = TryClearCardsFromVolumes();

            RestoreCooldowns(save.SkillCooldowns);

            // Measure movement-dirtiness from wherever the camera ended up, restored or authored.
            Camera camera = _cameraService?.MainCamera;
            if (camera != null)
            {
                _lastMarkedPosition = camera.transform.position;
                _lastMarkedRotation = camera.transform.rotation;
            }

            // Only now is the live room the saved room, so capture and movement-dirty may run.
            _worldReady = true;

            // Commit a repaired candidate only after every part of restore completed. If the core
            // card apply throws, the exception handler leaves capture closed and the original DTO
            // untouched, so a partial room can never replace the last good file.
            if (worldResult.ShouldCommit)
            {
                save.World = worldResult.World;
                _saveCoordinator.MarkDirty();
                LogReconciliation(worldResult);
            }

            // Cards moved out of a box are only moved in the live room until the next save writes
            // them; the pass would move them again on every load until then, which is harmless.
            if (cleared > 0)
                _saveCoordinator.MarkDirty();
        }

        /// <summary>
        /// Moves loose cards that the room just restored inside a piece of furniture - the
        /// duplicates box, when it has been moved onto where they lie - to beside it, so every card
        /// stays where the player can see and take it. See <see cref="CardClearanceVolume"/>.
        ///
        /// Everything here is guarded: this runs on the load path before world capture is switched
        /// on, and an exception escaping it would leave the player's progress silently unsaved for
        /// the whole session. A card that cannot be moved is simply left where it was.
        /// </summary>
        private int TryClearCardsFromVolumes()
        {
            try
            {
                CardClearanceVolume[] volumes = UnityEngine.Object.FindObjectsByType<CardClearanceVolume>(
                    FindObjectsInactive.Exclude,
                    FindObjectsSortMode.None);
                if (volumes.Length == 0)
                    return 0;

                // Only cards lying loose in the room: not in the hand or under inspection, not
                // standing in a house of cards, not stored in a container, not about to be filed.
                var loose = new List<Card>();
                foreach (Card card in UnityEngine.Object.FindObjectsByType<Card>(
                             FindObjectsInactive.Exclude,
                             FindObjectsSortMode.None))
                {
                    if (card == null || _filedOnLoad.Contains(card) || card.Identity == null ||
                        card.IsHeld || card.IsInspected || card.House != null ||
                        CardStackContainer.IsStored(card))
                    {
                        continue;
                    }

                    loose.Add(card);
                }

                int moved = 0;
                foreach (CardClearanceVolume volume in volumes)
                {
                    if (volume == null)
                        continue;

                    try
                    {
                        moved += volume.Clear(loose);
                    }
                    catch (Exception exception)
                    {
                        Debug.LogError(
                            $"[{nameof(WorldSaveService)}] Could not clear cards out of '{volume.name}'.",
                            volume);
                        Debug.LogException(exception, volume);
                    }
                }

                return moved;
            }
            catch (Exception exception)
            {
                Debug.LogError($"[{nameof(WorldSaveService)}] The card clearance pass failed.");
                Debug.LogException(exception);
                return 0;
            }
            finally
            {
                _filedOnLoad.Clear();
            }
        }

        private void OnApplyFailed(Exception exception)
        {
            if (exception is OperationCanceledException)
                return;

            Debug.LogError(
                $"[{nameof(WorldSaveService)}] The saved room could not be restored. World capture " +
                "will stay disabled so a partial room cannot overwrite the last good snapshot.");
            Debug.LogException(exception);
        }

        // Walking the room does not otherwise touch the save, so nudge it dirty when the camera has
        // actually moved. That is what lets autosave notice a stroll that never picked up a card.
        public void Tick()
        {
            if (!_worldReady)
                return;

            Camera camera = _cameraService?.MainCamera;
            if (camera == null || _saveCoordinator == null)
                return;

            Transform t = camera.transform;
            bool moved = (t.position - _lastMarkedPosition).sqrMagnitude > MoveEpsilonSqr;
            bool turned = Quaternion.Angle(t.rotation, _lastMarkedRotation) > TurnEpsilonDegrees;
            if (!moved && !turned)
                return;

            _lastMarkedPosition = t.position;
            _lastMarkedRotation = t.rotation;
            _saveCoordinator.MarkDirty();
        }

        public void CaptureForSave()
        {
            // Before the loaded room is applied, the live scene is still the authored starting
            // state; capturing it would overwrite the good save. Failing the whole write is vital:
            // a silent return would still persist the album, producing a newer Album with an older
            // World and turning filed cards into physical clones on the next load.
            if (!_worldReady)
            {
                throw new InvalidOperationException(
                    $"{nameof(WorldSaveService)} cannot capture before the saved room is ready.");
            }

            GameSave save = _saveService?.CurrentSave;
            if (save == null)
                throw new InvalidOperationException("There is no loaded game save to capture.");

            save.World = CaptureWorld();
            save.SkillCooldowns = CaptureCooldowns();
        }

        private WorldState CaptureWorld()
        {
            // Asked once for the whole room rather than per card: it is the same answer
            // for all of them, and the walk is over a couple of thousand cards.
            bool hiddenGame = _saveService?.CurrentSave?.HiddenCards == true;

            var world = new WorldState
            {
                // Preserve an unsupported future/alternate revision rather than silently blessing
                // it as this layout. A fresh or successfully reconciled world uses the current one.
                CardInventoryRevision =
                    _saveService?.CurrentSave?.World?.CardInventoryRevision
                    ?? CurrentCardInventoryRevision,
                HandLayout = (_hand != null ? _hand.Layout : CardHandLayout.Pile).ToString(),
                HeldCards = new List<SavedCard>(),
                GroundCards = new List<SavedGroundCard>(),
            };

            Camera camera = _cameraService?.MainCamera;
            if (camera != null)
            {
                world.PlayerPosition = new SaveVector3(camera.transform.position);
                world.PlayerRotation = new SaveQuaternion(camera.transform.rotation);
            }

            if (_hand != null)
            {
                foreach (Card card in _hand.Cards)
                {
                    if (TryReadIdentity(card, out string setId, out int number))
                        world.HeldCards.Add(new SavedCard { SetId = setId, Number = number });
                }
            }

            // Every resting card in the room. Held cards report IsHeld and are captured above; filed
            // cards no longer exist as objects. A card mid-throw is caught at its current pose and
            // will simply be frozen there on load.
            foreach (Card card in UnityEngine.Object.FindObjectsByType<Card>(FindObjectsSortMode.None))
            {
                if (card == null || card.IsHeld || !TryReadIdentity(card, out string setId, out int number))
                    continue;

                Transform t = card.transform;
                var saved = new SavedGroundCard
                {
                    SetId = setId,
                    Number = number,
                    Position = new SaveVector3(t.position),
                    Rotation = new SaveQuaternion(t.rotation),

                    // What the player knows, not what the card currently looks like. A card
                    // that has never been in their hands is saved hidden even if the pass that
                    // hides the room has not run yet - which takes the whole question of
                    // ordering between the save and that pass off the table. In an ordinary game
                    // the gate below is false for every card and the attribute keeps the field
                    // out of the file entirely.
                    Hidden = hiddenGame && !card.IsKnown,
                };

                CardStackContainer container = card.GetComponentInParent<CardStackContainer>();
                if (container != null && container.TryGetSavedPlacement(
                        card, out int slot, out Vector3 localPosition,
                        out Quaternion localRotation))
                {
                    saved.ContainerId = container.ContainerId;
                    saved.ContainerSlot = slot;
                    saved.ContainerLocalPosition = new SaveVector3(localPosition);
                    saved.ContainerLocalRotation = new SaveQuaternion(localRotation);
                }

                world.GroundCards.Add(saved);
            }

            return world;
        }

        private List<SkillCooldownState> CaptureCooldowns()
        {
            var cooldowns = new List<SkillCooldownState>();
            if (_skills == null)
                return cooldowns;

            foreach (SkillCooldownSnapshot cd in _skills.GetActiveCooldowns())
            {
                cooldowns.Add(new SkillCooldownState
                {
                    SkillId = cd.Id.ToString(),
                    Remaining = cd.Remaining,
                    Total = cd.Total,
                    ActiveRemaining = cd.ActiveRemaining,
                    ActiveTotal = cd.ActiveTotal,
                });
            }

            return cooldowns;
        }

        private WorldApplyResult ApplyWorld(WorldState source, List<AlbumPlacement> album)
        {
            // Asked once for the whole room rather than per card: it is the same answer
            // for all of them, and the walk is over a couple of thousand cards.
            bool hiddenGame = _saveService?.CurrentSave?.HiddenCards == true;

            Dictionary<CardRef, List<Card>> byRef = MapSceneCards();
            Dictionary<CardRef, int> authoredCounts = CountAuthoredCards(byRef);
            List<AlbumPlacement> effectiveAlbum = EffectiveAlbumPlacements(album);
            WorldState world = CopyWorld(source);

            bool revisionSupported = source.CardInventoryRevision == CurrentCardInventoryRevision
                                     || (CurrentCardInventoryRevision == 1 &&
                                         source.CardInventoryRevision == 0);
            bool inventoryComplete = HasCompleteAuthoredInventory(authoredCounts);
            bool canReconcile = revisionSupported && inventoryComplete;
            int dropped = 0;
            Dictionary<CardRef, int> droppedByRef = null;

            if (canReconcile)
            {
                dropped = ReconcileWorldCards(
                    world, effectiveAlbum, authoredCounts, out droppedByRef);
                world.CardInventoryRevision = CurrentCardInventoryRevision;
            }
            else if (!revisionSupported)
            {
                Debug.LogWarning(
                    $"[{nameof(WorldSaveService)}] World card inventory revision " +
                    $"{source.CardInventoryRevision} is not supported by revision " +
                    $"{CurrentCardInventoryRevision}; preserving every saved card.");
            }

            // Before anything else takes a card: a house-of-cards member whose own saved row still
            // stands it in its slot gets that row. It has to come first, because everything below
            // picks between duplicate copies by distance, and a house copy is often the nearest.
            Card[] houseSlotCards = ClaimHouseSlots(byRef, world.GroundCards);

            // Use exactly the rows LocalCardAlbum accepts. A corrupt file can contain two rows for
            // one slot; consuming both here while the album keeps only the first would delete a
            // legitimate physical card.
            RemoveFiledCards(byRef, effectiveAlbum, _filedOnLoad);

            var held = new List<Card>();
            if (world.HeldCards != null)
            {
                Vector3 handPosition = _hand != null ? _hand.transform.position : Vector3.zero;
                Quaternion handRotation = _hand != null ? _hand.transform.rotation : Quaternion.identity;

                foreach (SavedCard saved in world.HeldCards)
                {
                    if (saved == null)
                        continue;

                    Card card = TakeOrCreate(
                        byRef, saved.SetId, saved.Number, handPosition, handRotation,
                        preferredContainerId: null,
                        preferOutsideContainers: true,
                        canReconcile ? authoredCounts : null);
                    if (card != null)
                        held.Add(card);
                }
            }

            _hand?.Restore(held, ParseLayout(world.HandLayout));

            if (world.GroundCards != null)
            {
                for (int i = 0; i < world.GroundCards.Count; i++)
                {
                    SavedGroundCard saved = world.GroundCards[i];
                    if (saved == null)
                        continue;

                    Vector3 position = saved.Position.ToVector3();
                    Quaternion rotation = saved.Rotation.ToQuaternion();

                    Card card = houseSlotCards != null ? houseSlotCards[i] : null;
                    if (card == null)
                    {
                        card = TakeOrCreate(
                            byRef, saved.SetId, saved.Number, position, rotation, saved.ContainerId,
                            preferOutsideContainers: false,
                            canReconcile ? authoredCounts : null);
                    }

                    if (card == null)
                        continue;

                    // Before the three ways this row can be placed diverge, so one line covers a
                    // container row, the legacy container migration and a plain floor card alike.
                    //
                    // Only in a game being played with hidden cards. Marking a card known is a
                    // one-way door - nothing puts it back under the cover - so doing it for every
                    // row of every save would be writing a decision about a mode that save is not
                    // playing, and one bad ordering would leave a slot permanently unhideable.
                    if (hiddenGame)
                    {
                        if (saved.Hidden)
                            card.SetHidden(true);
                        else
                            card.MarkKnown();
                    }

                    if (!string.IsNullOrEmpty(saved.ContainerId) &&
                        CardStackContainer.TryFindById(saved.ContainerId, out CardStackContainer container) &&
                        container.RestoreCard(
                            card,
                            saved.ContainerSlot,
                            saved.ContainerLocalPosition.ToVector3(),
                            saved.ContainerLocalRotation.ToQuaternion()))
                    {
                        continue;
                    }

                    // Saves written before container metadata existed still carry the exact world
                    // pose. If the nearest authored copy is already a child of a container at that
                    // same pose, preserve that membership as a lossless best-effort migration.
                    CardStackContainer legacyContainer =
                        card.GetComponentInParent<CardStackContainer>();
                    if (string.IsNullOrEmpty(saved.ContainerId) && legacyContainer != null &&
                        (card.transform.position - position).sqrMagnitude <= 0.0004f &&
                        legacyContainer.TryGetSavedPlacement(
                            card, out int legacySlot, out _, out _) &&
                        legacyContainer.RestoreCard(
                            card,
                            legacySlot,
                            legacyContainer.transform.InverseTransformPoint(position),
                            Quaternion.Inverse(legacyContainer.transform.rotation) * rotation))
                    {
                        continue;
                    }

                    if (!string.IsNullOrEmpty(saved.ContainerId))
                    {
                        Debug.LogWarning(
                            $"[{nameof(WorldSaveService)}] Could not restore {saved.SetId}#" +
                            $"{saved.Number} into container '{saved.ContainerId}' slot " +
                            $"{saved.ContainerSlot}; placed it in the room instead.");
                    }

                    PlaceOnGround(card, position, rotation);
                }
            }

            // Whatever is left in byRef is a card the save never mentioned - new content added since
            // the save was written. Left where the scene authored it.

            bool revisionChanged = canReconcile
                                   && source.CardInventoryRevision != CurrentCardInventoryRevision;
            return new WorldApplyResult(
                world,
                dropped,
                droppedByRef,
                dropped > 0 || revisionChanged);
        }

        private Dictionary<CardRef, List<Card>> MapSceneCards()
        {
            var byRef = new Dictionary<CardRef, List<Card>>();

            foreach (Card card in UnityEngine.Object.FindObjectsByType<Card>(
                         FindObjectsInactive.Include,
                         FindObjectsSortMode.None))
            {
                if (card == null || !TryReadIdentity(card, out string setId, out int number))
                    continue;

                var key = new CardRef(setId, number);
                if (!byRef.TryGetValue(key, out List<Card> copies))
                    byRef[key] = copies = new List<Card>();

                copies.Add(card);
            }

            return byRef;
        }

        private static Dictionary<CardRef, int> CountAuthoredCards(
            Dictionary<CardRef, List<Card>> byRef)
        {
            var counts = new Dictionary<CardRef, int>();
            foreach (KeyValuePair<CardRef, List<Card>> entry in byRef)
                counts[entry.Key] = entry.Value?.Count ?? 0;

            return counts;
        }

        private bool HasCompleteAuthoredInventory(Dictionary<CardRef, int> authoredCounts)
        {
            if (_catalog?.Sets == null)
            {
                Debug.LogError(
                    $"[{nameof(WorldSaveService)}] Cannot verify the authored card inventory " +
                    "without a catalog; saved cards will be preserved without reconciliation.");
                return false;
            }

            var actualBySet = new Dictionary<string, int>();
            foreach (KeyValuePair<CardRef, int> entry in authoredCounts)
            {
                if (!entry.Key.IsValid || entry.Value <= 0)
                    continue;

                actualBySet.TryGetValue(entry.Key.SetId, out int count);
                actualBySet[entry.Key.SetId] = count + entry.Value;
            }

            bool complete = true;
            foreach (CardSetDefinition set in _catalog.Sets)
            {
                if (set == null || string.IsNullOrEmpty(set.SetId))
                {
                    complete = false;
                    continue;
                }

                actualBySet.TryGetValue(set.SetId, out int actual);
                int expected = set.CardCount + set.DuplicateCount;
                if (actual != expected)
                {
                    complete = false;
                    Debug.LogError(
                        $"[{nameof(WorldSaveService)}] Authored inventory for '{set.SetId}' is " +
                        $"{actual}, expected {expected}; saved cards will not be removed.");
                }

                int missing = 0;
                for (int number = 1; number <= set.CardCount; number++)
                {
                    if (authoredCounts.TryGetValue(
                            new CardRef(set.SetId, number), out int copies) && copies > 0)
                    {
                        continue;
                    }

                    complete = false;
                    missing++;
                }

                if (missing > 0)
                {
                    Debug.LogError(
                        $"[{nameof(WorldSaveService)}] Authored inventory for '{set.SetId}' is " +
                        $"missing {missing} catalog card identities; saved cards will not be removed.");
                }
            }

            return complete;
        }

        private static List<AlbumPlacement> EffectiveAlbumPlacements(List<AlbumPlacement> album)
        {
            var result = new List<AlbumPlacement>();
            if (album == null)
                return result;

            var occupied = new HashSet<(string PageSetId, int Slot)>();
            foreach (AlbumPlacement placement in album)
            {
                if (placement == null || string.IsNullOrEmpty(placement.PageSetId))
                    continue;

                var card = new CardRef(placement.CardSetId, placement.CardNumber);
                if (!card.IsValid || !occupied.Add((placement.PageSetId, placement.Slot)))
                    continue;

                result.Add(placement);
            }

            return result;
        }

        private static WorldState CopyWorld(WorldState source)
        {
            return new WorldState
            {
                CardInventoryRevision = source.CardInventoryRevision,
                PlayerPosition = source.PlayerPosition,
                PlayerRotation = source.PlayerRotation,
                HandLayout = source.HandLayout,
                HeldCards = source.HeldCards == null
                    ? null
                    : new List<SavedCard>(source.HeldCards),
                GroundCards = source.GroundCards == null
                    ? null
                    : new List<SavedGroundCard>(source.GroundCards),
            };
        }

        private static int ReconcileWorldCards(
            WorldState world,
            List<AlbumPlacement> album,
            Dictionary<CardRef, int> authoredCounts,
            out Dictionary<CardRef, int> droppedByRef)
        {
            var remaining = new Dictionary<CardRef, int>(authoredCounts);
            foreach (AlbumPlacement placement in album)
            {
                var key = new CardRef(placement.CardSetId, placement.CardNumber);
                if (remaining.TryGetValue(key, out int copies) && copies > 0)
                    remaining[key] = copies - 1;
            }

            List<SavedCard> held = world.HeldCards;
            List<SavedGroundCard> ground = world.GroundCards;
            var keepHeld = held == null ? null : new bool[held.Count];
            var keepGround = ground == null ? null : new bool[ground.Count];
            droppedByRef = new Dictionary<CardRef, int>();

            // A recognised container placement is the strongest evidence of an intentional,
            // correctly stored duplicate. Preserve those before deciding between a held card and
            // an ordinary ground row left behind by a stale snapshot.
            if (ground != null)
            {
                for (int i = 0; i < ground.Count; i++)
                {
                    SavedGroundCard saved = ground[i];
                    if (saved != null && !string.IsNullOrEmpty(saved.ContainerId))
                    {
                        keepGround[i] = ClaimSavedCard(
                            saved, remaining, droppedByRef);
                    }
                }
            }

            if (held != null)
            {
                for (int i = 0; i < held.Count; i++)
                    keepHeld[i] = ClaimSavedCard(held[i], remaining, droppedByRef);
            }

            if (ground != null)
            {
                for (int i = 0; i < ground.Count; i++)
                {
                    SavedGroundCard saved = ground[i];
                    if (saved == null || string.IsNullOrEmpty(saved.ContainerId))
                    {
                        keepGround[i] = ClaimSavedCard(
                            saved, remaining, droppedByRef);
                    }
                }
            }

            int dropped = 0;
            foreach (int count in droppedByRef.Values)
                dropped += count;

            if (held != null && dropped > 0)
                world.HeldCards = CopyKept(held, keepHeld);

            if (ground != null && dropped > 0)
                world.GroundCards = CopyKept(ground, keepGround);

            return dropped;
        }

        private static bool ClaimSavedCard(
            SavedCard saved,
            Dictionary<CardRef, int> remaining,
            Dictionary<CardRef, int> droppedByRef)
        {
            if (saved == null)
                return true;

            var key = new CardRef(saved.SetId, saved.Number);

            // A row absent from the current scene is not proof that it is corrupt. It may belong to
            // content removed from this layout; keep the existing prefab fallback for that case.
            if (!remaining.TryGetValue(key, out int copies))
                return true;

            if (copies > 0)
            {
                remaining[key] = copies - 1;
                return true;
            }

            droppedByRef.TryGetValue(key, out int dropped);
            droppedByRef[key] = dropped + 1;
            return false;
        }

        private static List<T> CopyKept<T>(List<T> source, bool[] keep)
        {
            var result = new List<T>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                if (keep[i])
                    result.Add(source[i]);
            }

            return result;
        }

        /// <summary>
        /// Pairs every house-of-cards member with its own saved row - a plain floor row that stands
        /// it exactly in its slot - and takes it out of the pool, so no other row can have it.
        /// Returns the cards indexed like <paramref name="ground"/>, or null when there are none.
        ///
        /// A house member and its duplicate twin share one identity, so to the rest of the restore
        /// they are interchangeable, and it picks between them by distance: the album removal from
        /// the world origin, the hand from its anchor, a floor row from wherever it lies. The house
        /// copies stand near the middle of the room and usually win - the house copy was destroyed
        /// for a filed twin, or lifted into the hand for a held one, and the twin was set down in
        /// its slot instead. The twin looks the same but is no member, so the house read as broken
        /// and could never come down again. A row that stands a member in its own slot can only
        /// have come from the card that was standing there, so claiming those first puts every
        /// member back where it was and leaves the other roles to the twins.
        /// </summary>
        private static Card[] ClaimHouseSlots(
            Dictionary<CardRef, List<Card>> byRef,
            List<SavedGroundCard> ground)
        {
            if (ground == null)
                return null;

            Card[] claimed = null;

            for (int i = 0; i < ground.Count; i++)
            {
                SavedGroundCard saved = ground[i];

                // A card stored in a container is not standing in a house, whatever its pose.
                if (saved == null || !string.IsNullOrEmpty(saved.ContainerId))
                    continue;

                var key = new CardRef(saved.SetId, saved.Number);
                if (!byRef.TryGetValue(key, out List<Card> copies))
                    continue;

                Vector3 position = saved.Position.ToVector3();
                Quaternion rotation = saved.Rotation.ToQuaternion();

                for (int c = 0; c < copies.Count; c++)
                {
                    Card candidate = copies[c];
                    if (candidate == null || candidate.House == null ||
                        !candidate.House.IsOwnSlot(candidate, position, rotation))
                    {
                        continue;
                    }

                    claimed ??= new Card[ground.Count];
                    claimed[i] = candidate;

                    copies.RemoveAt(c);
                    if (copies.Count == 0)
                        byRef.Remove(key);

                    break;
                }
            }

            return claimed;
        }

        private static void RemoveFiledCards(
            Dictionary<CardRef, List<Card>> byRef,
            List<AlbumPlacement> album,
            HashSet<Card> filed)
        {
            if (album == null)
                return;

            foreach (AlbumPlacement placement in album)
            {
                if (placement == null || string.IsNullOrEmpty(placement.CardSetId))
                    continue;

                var key = new CardRef(placement.CardSetId, placement.CardNumber);
                Card card = TakeCandidate(byRef, key, Vector3.zero, preferredContainerId: null,
                    preferOutsideContainers: true);
                if (card == null)
                    continue;

                filed.Add(card);
                UnityEngine.Object.Destroy(card.gameObject);
            }
        }

        private Card TakeOrCreate(
            Dictionary<CardRef, List<Card>> byRef,
            string setId,
            int number,
            Vector3 position,
            Quaternion rotation,
            string preferredContainerId,
            bool preferOutsideContainers,
            Dictionary<CardRef, int> authoritativeAuthoredCounts)
        {
            var key = new CardRef(setId, number);
            Card existing = TakeCandidate(
                byRef,
                key,
                position,
                preferredContainerId,
                preferOutsideContainers);
            if (existing != null)
                return existing;

            // Reconciliation reserved no more saved rows than this verified scene authors. If the
            // pool is nevertheless exhausted, cloning a known identity would violate that invariant
            // and recreate the exact corruption this loader is repairing.
            if (authoritativeAuthoredCounts != null &&
                authoritativeAuthoredCounts.ContainsKey(key))
            {
                Debug.LogError(
                    $"[{nameof(WorldSaveService)}] Authored pool for {key} was exhausted while " +
                    "restoring a reconciled save; the surplus row was ignored.");
                return null;
            }

            // Not authored in this scene (e.g. content added after the save, or a trimmed scene) -
            // build it from the catalog prefab so the save is still honoured.
            Card prefab = ResolvePrefab(key);
            if (prefab == null)
            {
                Debug.LogWarning(
                    $"[{nameof(WorldSaveService)}] Save names {key} but the catalog cannot build it.");

                return null;
            }

            return _cardFactory.Create(prefab, position, rotation);
        }

        private static Card TakeCandidate(
            Dictionary<CardRef, List<Card>> byRef,
            CardRef key,
            Vector3 wantedPosition,
            string preferredContainerId,
            bool preferOutsideContainers)
        {
            if (!byRef.TryGetValue(key, out List<Card> copies) || copies.Count == 0)
                return null;

            int bestIndex = -1;
            float bestScore = float.PositiveInfinity;

            for (int i = 0; i < copies.Count; i++)
            {
                Card candidate = copies[i];
                if (candidate == null)
                    continue;

                CardStackContainer container = candidate.GetComponentInParent<CardStackContainer>();
                float preference = 0f;
                if (!string.IsNullOrEmpty(preferredContainerId))
                    preference = container != null && container.ContainerId == preferredContainerId ? 0f : 1000000f;
                else if (preferOutsideContainers && container != null)
                    preference = 1000000f;

                float score = preference + (candidate.transform.position - wantedPosition).sqrMagnitude;
                if (score >= bestScore)
                    continue;

                bestScore = score;
                bestIndex = i;
            }

            if (bestIndex < 0)
                return null;

            Card chosen = copies[bestIndex];
            copies.RemoveAt(bestIndex);
            if (copies.Count == 0)
                byRef.Remove(key);

            return chosen;
        }

        private static void PlaceOnGround(Card card, Vector3 position, Quaternion rotation)
        {
            card.StopAnimation();

            // A card standing in a house of cards keeps its place under that house. The house reads
            // "am I still whole" off each member's pose in its own local space, so cutting the card
            // loose here - as every other ground card is - left every loaded house permanently
            // uncollapsible: its members' local poses were suddenly world poses and could never
            // match again. Restoring the world pose in place re-derives the same local pose the
            // card was saved at, so a house left standing loads standing and still comes down.
            // A house that was already down is cut loose afterwards, by SettleHouses.
            if (card.House == null)
                card.transform.SetParent(null, worldPositionStays: true);

            card.transform.SetPositionAndRotation(position, rotation);
            card.FreezeInPlace();
        }

        /// <summary>
        /// Lets every house of cards look at the room the save just rebuilt and decide whether it is
        /// still standing. Run once the last card is in place, because a house cannot tell until
        /// all of its members are where the save wants them.
        /// </summary>
        private static void SettleHouses()
        {
            foreach (CardHouse house in
                     UnityEngine.Object.FindObjectsByType<CardHouse>(FindObjectsSortMode.None))
            {
                if (house == null)
                    continue;

                try
                {
                    house.SettleAfterRestore();
                }
                catch (Exception exception)
                {
                    // House visuals are ancillary to the card inventory. A broken house must not
                    // leave world capture disabled after every card was restored successfully.
                    Debug.LogError(
                        $"[{nameof(WorldSaveService)}] A card house could not settle after load.",
                        house);
                    Debug.LogException(exception, house);
                }
            }
        }

        private void TryApplyPlayerPose(WorldState world)
        {
            try
            {
                ApplyPlayerPose(world);
            }
            catch (Exception exception)
            {
                // Keep the current authored pose. Card state is already complete and safe to save.
                Debug.LogError(
                    $"[{nameof(WorldSaveService)}] The saved player pose could not be restored.");
                Debug.LogException(exception);
            }
        }

        /// <summary>
        /// Stands the player at the level's <see cref="Vesolovsky.Game.Levels.LevelArrivalPoint"/>
        /// when this room was reached through a portal. The arrival is taken either way, so a later
        /// load from the menu never mistakes itself for one. Guarded like the pose restore: a failure
        /// keeps whatever pose the camera already has.
        /// </summary>
        private void TryApplyArrival()
        {
            try
            {
                if (!LevelArrival.Consume())
                    return;

                var point = UnityEngine.Object.FindFirstObjectByType<Vesolovsky.Game.Levels.LevelArrivalPoint>();
                Camera camera = _cameraService?.MainCamera;
                if (point == null || camera == null)
                    return;

                camera.transform.position = point.Position;
                _cameraHeading?.SetAim(point.Yaw, point.Pitch);
            }
            catch (Exception exception)
            {
                Debug.LogError($"[{nameof(WorldSaveService)}] The arrival pose could not be applied.");
                Debug.LogException(exception);
            }
        }

        private void ApplyPlayerPose(WorldState world)
        {
            Camera camera = _cameraService?.MainCamera;
            if (camera == null)
                return;

            // A never-captured pose is all zeros - an invalid quaternion. Skip it rather than
            // teleport the camera to the origin facing nowhere. (Quaternion.== can't detect this:
            // its dot-product test reads two zero quaternions as unequal, so check the fields.)
            SaveQuaternion r = world.PlayerRotation;
            if (r.X == 0f && r.Y == 0f && r.Z == 0f && r.W == 0f)
                return;

            camera.transform.position = world.PlayerPosition.ToVector3();

            // Heading and tilt both, though the tilt is only honoured while free look is on - the
            // look controller decides that, because it owns whether the tilt is the player's at all.
            Vector3 euler = r.ToQuaternion().eulerAngles;
            _cameraHeading?.SetAim(euler.y, euler.x);
        }

        private void RestoreCooldowns(List<SkillCooldownState> cooldowns)
        {
            if (cooldowns == null || _skills == null)
                return;

            foreach (SkillCooldownState cd in cooldowns)
            {
                if (cd == null || string.IsNullOrEmpty(cd.SkillId))
                    continue;

                try
                {
                    if (Enum.TryParse(cd.SkillId, out SkillId id))
                    {
                        _skills.RestoreCooldown(
                            id, cd.Remaining, cd.Total, cd.ActiveRemaining, cd.ActiveTotal);
                    }
                    else
                    {
                        Debug.LogWarning(
                            $"[{nameof(WorldSaveService)}] Save has an unknown skill '{cd.SkillId}'.");
                    }
                }
                catch (Exception exception)
                {
                    // One optional cooldown cannot be allowed to suppress all future world saves.
                    Debug.LogError(
                        $"[{nameof(WorldSaveService)}] Could not restore cooldown '{cd.SkillId}'.");
                    Debug.LogException(exception);
                }
            }
        }

        private static void LogReconciliation(WorldApplyResult result)
        {
            if (result.Dropped <= 0)
                return;

            var details = new List<string>();
            if (result.DroppedByRef != null)
            {
                foreach (KeyValuePair<CardRef, int> entry in result.DroppedByRef)
                    details.Add($"{entry.Key} x{entry.Value}");
            }

            details.Sort(StringComparer.Ordinal);
            Debug.LogWarning(
                $"[{nameof(WorldSaveService)}] Repaired the save by dropping " +
                $"{result.Dropped} surplus world card record(s): {string.Join(", ", details)}. " +
                "Album placements were preserved.");
        }

        private readonly struct WorldApplyResult
        {
            public readonly WorldState World;
            public readonly int Dropped;
            public readonly Dictionary<CardRef, int> DroppedByRef;
            public readonly bool ShouldCommit;

            public WorldApplyResult(
                WorldState world,
                int dropped,
                Dictionary<CardRef, int> droppedByRef,
                bool shouldCommit)
            {
                World = world;
                Dropped = dropped;
                DroppedByRef = droppedByRef;
                ShouldCommit = shouldCommit;
            }
        }

        private Card ResolvePrefab(CardRef card)
        {
            CardSetDefinition set = _catalog?.FindSet(card.SetId);
            if (set == null || !set.TryGetCard(card.Number, out CardIdentity identity))
                return null;

            return identity.TryGetComponent(out Card prefab) ? prefab : null;
        }

        private void OnHandChanged() => _saveCoordinator?.MarkDirty();

        private static bool TryReadIdentity(Card card, out string setId, out int number)
        {
            setId = null;
            number = 0;

            CardIdentity identity = card != null ? card.Identity : null;
            if (identity == null || string.IsNullOrEmpty(identity.SetId))
                return false;

            setId = identity.SetId;
            number = identity.Number;
            return true;
        }

        private static CardHandLayout ParseLayout(string layout)
        {
            return Enum.TryParse(layout, out CardHandLayout parsed) ? parsed : CardHandLayout.Pile;
        }
    }
}
