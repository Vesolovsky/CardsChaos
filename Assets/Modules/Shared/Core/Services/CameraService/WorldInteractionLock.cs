using System;
using System.Collections.Generic;
using UnityEngine;

namespace Vesolovsky.Core.Services
{
    /// <summary>
    /// The single switch that says whether the player is still driving the room, or whether
    /// something else has taken it over - the card close-up, the album.
    ///
    /// Held rather than flipped. Every takeover keeps a handle and the room only comes back once
    /// the last one is let go, so two overlapping takeovers cannot hand control back while the
    /// other is still using it. A plain boolean gets that wrong the first time two of them
    /// overlap, and the symptom - a camera that pans behind an open panel - is a long way from
    /// the cause.
    /// </summary>
    public interface IWorldInteractionLock
    {
        /// <summary>True while anything at all is holding the room.</summary>
        bool IsLocked { get; }

        /// <summary>
        /// Takes the room. Dispose the handle to give it back; disposing twice is harmless, so
        /// callers are free to clean up on both an explicit close and their own teardown.
        /// </summary>
        /// <param name="owner">Only ever used to name the holder in diagnostics.</param>
        IDisposable Acquire(object owner);
    }

    public sealed class WorldInteractionLock : IWorldInteractionLock, IDisposable
    {
        private readonly HashSet<Handle> _holders = new HashSet<Handle>();

        private bool _disposed;

        /// <summary>
        /// Whether the player is out in the room with nothing on top of it, readable without a
        /// container. It exists for the crosshair, which is drawn by a component on the project
        /// context and therefore cannot be handed a scene-scoped service: on a pad the crosshair is
        /// where the player aims, so it belongs on screen exactly while the room is theirs to aim
        /// at - not in the menu, which has no lock at all, and not behind an open album.
        ///
        /// False whenever no lock exists, which is the honest answer for a scene that has no room.
        /// </summary>
        public static bool RoomIsLive { get; private set; }

        /// <summary>
        /// Set by a room UI that has just handed the room back but is not finished with it - the skill
        /// wheel, between committing to a pick and performing it. The camera treats it exactly like a
        /// held lock for the purpose of STARTING a mouse-look drag.
        ///
        /// It exists because handing the room back is not instantaneous in effect: the things the
        /// wheel opens refuse while the room is held, so it has to be free for a frame or two before
        /// the pick fires. Mouse look would re-open its drag in that window and turn the view on
        /// whatever was left of the flick that picked - a permanent change, landing exactly as the
        /// panel they picked appears over it. A flag rather than a longer hold, because a longer hold
        /// is the thing that made the pick refuse in the first place.
        ///
        /// Static for the same reason <see cref="RoomIsLive"/> is: the camera reads it without an
        /// opinion about who set it, and whoever sets it clears it on every path out.
        /// </summary>
        public static bool MouseLookSuppressed { get; set; }

        public bool IsLocked => _holders.Count > 0;

        public WorldInteractionLock()
        {
            RefreshRoomIsLive();
        }

        public void Dispose()
        {
            // The scene holding the room is going away; the next one has no room until its own
            // lock says otherwise.
            _disposed = true;
            RoomIsLive = false;
        }

        public IDisposable Acquire(object owner)
        {
            var handle = new Handle(this, owner);
            _holders.Add(handle);
            RefreshRoomIsLive();

            return handle;
        }

        /// <summary>
        /// Says whether the room is live, and refuses to say so once this lock is gone.
        ///
        /// The guard is about teardown order. A scene can be unloaded with the room still held -
        /// the endgame does exactly that, loading the credits from inside an album that never
        /// closes - and the holder is a view in its own sub-container, torn down independently of
        /// this. Let go of after <see cref="Dispose"/>, an unguarded refresh reads "no holders,
        /// so the room is live" and leaves that on a static which outlives the scene: the next
        /// screen is a menu with a crosshair over it and, since the pad's button navigator stands
        /// down while the room is live, nothing on it can be selected.
        /// </summary>
        private void RefreshRoomIsLive() => RoomIsLive = !_disposed && _holders.Count == 0;

        private void Release(Handle handle)
        {
            if (_holders.Remove(handle))
            {
                RefreshRoomIsLive();
                return;
            }

            // Getting here means a handle outlived the lock it came from, which in practice means
            // two locks exist where the container was meant to provide one.
            Debug.LogError(
                $"[WorldInteractionLock] '{handle.Owner}' released a handle this lock never " +
                "issued. Check that the lock is bound AsSingle.");
        }

        private sealed class Handle : IDisposable
        {
            private readonly WorldInteractionLock _lock;
            private bool _released;

            public object Owner { get; }

            public Handle(WorldInteractionLock owningLock, object owner)
            {
                _lock = owningLock;
                Owner = owner;
            }

            public void Dispose()
            {
                if (_released)
                    return;

                _released = true;
                _lock.Release(this);
            }
        }
    }
}
