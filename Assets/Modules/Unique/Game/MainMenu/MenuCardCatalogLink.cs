using CardsChaos.Cards;
using UnityEngine;

namespace Vesolovsky.Game.MainMenu
{
    /// <summary>
    /// A pointer from a Resources folder to one level's <see cref="CardCatalog"/>, so the main menu
    /// can load that catalog when it wants to rather than with the scene.
    ///
    /// The menu used to hold both catalogs as plain serialized references, and a scene loads
    /// everything it references before it can show a frame: every card prefab, material and face
    /// of both levels, gigabytes of it, all before the menu appeared. Reached through one of these
    /// instead, a level's cards are loaded only when the menu actually asks for them - its album -
    /// and the menu itself comes up at once (see <see cref="LoadedLevelCardCatalog"/>).
    ///
    /// The catalogs themselves stay where they are - editor tools find them by path - and nothing
    /// is copied: a player build writes each object once, and the rooms that reference the same
    /// catalogs directly read them from the same place.
    /// </summary>
    [CreateAssetMenu(menuName = "CardsChaos/Menu Card Catalog Link", fileName = "MenuCardCatalogLink")]
    public class MenuCardCatalogLink : ScriptableObject
    {
        [Tooltip("The catalog of the level this link stands for.")]
        [SerializeField] private CardCatalog catalog;

        public CardCatalog Catalog => catalog;
    }
}
