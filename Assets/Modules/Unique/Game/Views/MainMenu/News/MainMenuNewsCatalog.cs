using System;
using System.Collections.Generic;
using UnityEngine;

namespace Vesolovsky.Game.Views.MainMenu
{
    /// <summary>
    /// One thing the news panel can show: a picture, where it sends the player, and the line it
    /// says while the cursor is on it.
    /// </summary>
    [Serializable]
    public class MainMenuNewsItem
    {
        [Tooltip("The picture on the tile. An entry with no picture is skipped rather than drawn " +
                 "as a white box, so a row half-filled in is simply not in the panel yet.")]
        public Sprite Image;

        [Tooltip("Opened when the tile is clicked - through the Steam overlay where there is one, " +
                 "rather than by throwing the player out to a browser. Left empty the tile still " +
                 "shows and the click does nothing but say so in the log.")]
        public string Url;

        [Tooltip("The line shown while the cursor or the pad's focus is on this tile. Written in " +
                 "English, and that English IS the key the string table is looked up by - it has " +
                 "to match the table's English column character for character, commas included.")]
        [TextArea] public string HoverLine;

        [Tooltip("Off takes the tile out of the panel without deleting the row - for an " +
                 "announcement that has since happened, kept in case it is wanted again.")]
        public bool Shown = true;
    }

    /// <summary>
    /// Everything the main menu's news panel can show, in the order it shows it.
    ///
    /// One asset, one list: adding a piece of news is pressing + and filling in four fields, and
    /// reordering is dragging a row. That is the whole point of it being here rather than
    /// serialized on the panel - a list on a prefab means opening prefab mode to change the news,
    /// and a list in a scene means the news is different in every scene that has a menu.
    /// </summary>
    [CreateAssetMenu(menuName = "CardsChaos/Main Menu/News Catalog", fileName = "MainMenuNews")]
    public class MainMenuNewsCatalog : ScriptableObject
    {
        [Tooltip("Shown in this order, first at the top. Drag a row to move it; untick Shown to " +
                 "take one out without losing what it said.")]
        [SerializeField] private List<MainMenuNewsItem> items = new List<MainMenuNewsItem>();

        public IReadOnlyList<MainMenuNewsItem> Items => items;
    }
}
