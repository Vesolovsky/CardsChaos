using System;
using PrimeTween;
using RoboRyanTron.SearchableEnum;
using UnityEngine;

namespace CardsChaos.Cards
{
    /// <summary>
    /// What a card that has not been turned over yet looks like, and what happens when it is.
    ///
    /// Two halves, and they work in completely different ways.
    ///
    /// The cover is one <see cref="Material"/> shared by every hidden card in the room. Cards batch
    /// by shader and differ only in which textures their material names, so pointing two thousand
    /// renderers at a single material is not merely free - it is cheaper than the room is
    /// otherwise, one texture set instead of hundreds, and the per-card artwork stops being
    /// referenced at all and streams out.
    ///
    /// The burn is a separate object, spawned over the card for the second or so it takes. It wears
    /// a shell the shape of the card and burns itself away, and the ordinary card is simply behind
    /// it the whole time. That is why the card's own material never changes for the reveal and the
    /// card shader knows nothing about any of this: the effect is a thing in front of the card,
    /// not a state of it.
    /// </summary>
    [Serializable]
    public class CardHiddenLook
    {
        [Tooltip("The one material every hidden card in the room shares. It carries the cover art " +
                 "in both of the card shader's texture slots, which is what makes a hidden card " +
                 "read the same whichever way up it has landed. Left empty the mode cannot hide " +
                 "anything and says so once at startup.")]
        public Material Material;

        [Header("Turning over")]
        [Tooltip("Spawned over a card as it is picked up: a shell wearing the cover, which burns " +
                 "itself away to leave the real card behind it, with the embers that come off it. " +
                 "Left empty a card simply stops being hidden with no flourish.")]
        public CardCoverBurn Burn;

        [Tooltip("Seconds the burn takes, once the card has landed in the hand. The burn " +
                 "deliberately waits for the card to arrive rather than running during the " +
                 "flight, so it happens where the player is looking.")]
        [Min(0.05f)] public float Duration = 0.9f;

        [Tooltip("How the burn is paced. Anything that eases IN starts at a standstill, and on a " +
                 "card that has just landed that reads as the effect being late rather than as " +
                 "fire catching - which is why this is Linear by default.")]
        [SearchableEnum] public Ease Pace = Ease.Linear;

        [Tooltip("How far into the card's flight to the hand the burn starts, as a fraction of " +
                 "it. The card flies under an eased tween, so it looks home well before the " +
                 "tween ends - waiting for the whole thing reads as a pause. 1 waits for the " +
                 "clock, 0 lights the card the instant it leaves the floor.")]
        [Range(0f, 1f)] public float BurnStartsAt = 0.8f;

        [Header("The embers")]
        [Tooltip("These live here rather than on the burn prefab on purpose: the prefab is " +
                 "rebuilt from the shader pack every time its builder runs, so anything tuned " +
                 "on it would be thrown away. Tuned here it survives. " +
                 "How fast the whole ember system runs - the single most useful one when the " +
                 "embers feel like they are trailing the flame: it speeds up how quickly they " +
                 "appear, rise and fade, all together, without disturbing anything the pack " +
                 "authored.")]
        [Range(0.25f, 5f)] public float EmberSpeed = 1f;

        [Tooltip("How many embers, against what the pack emits. Their system ramps up from " +
                 "nothing with no opening burst, so the first moments of a short burn can look " +
                 "bare; more of them fills the edge in straight away.")]
        [Range(0.25f, 8f)] public float EmberRate = 1f;

        [Tooltip("How long each ember lasts, against the pack's one to three seconds. That is a " +
                 "long time next to a quick burn, and it is what makes the flakes hang in the " +
                 "air behind the flame instead of marking where it is now. Below 1 they keep up.")]
        [Range(0.2f, 2f)] public float EmberLife = 1f;
    }
}
