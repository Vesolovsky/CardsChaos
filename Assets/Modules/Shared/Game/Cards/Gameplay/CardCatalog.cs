using System.Collections.Generic;
using UnityEngine;

namespace CardsChaos.Cards
{
    public interface ICardCatalog
    {
        IReadOnlyList<Card> Cards { get; }

        /// <summary>
        /// Every set, in the order the album lists them down its left-hand side.
        /// </summary>
        IReadOnlyList<CardSetDefinition> Sets { get; }

        Card GetRandom();

        /// <summary>The set a card belongs to, or null when its id matches nothing.</summary>
        CardSetDefinition FindSet(string setId);
    }

    [CreateAssetMenu(menuName = "CardsChaos/Card Catalog", fileName = "CardCatalog")]
    public class CardCatalog : ScriptableObject, ICardCatalog
    {
        [SerializeField] private List<CardSetDefinition> sets = new List<CardSetDefinition>();

        // NonSerialized is load-bearing: Unity serializes private serializable fields
        // across domain reloads (including entering play mode), so without it a cached
        // list computed in edit mode leaks into every play session.
        [System.NonSerialized] private List<Card> _cards;

        public IReadOnlyList<Card> Cards
        {
            get
            {
#if UNITY_EDITOR
                // In the editor the sets list and each set's cards can change while the cached
                // list lives on (a set added in the Inspector, a set rebuilt by the builder), and
                // only a domain reload used to clear it. A stale list hid new sets from the Card
                // Placer while their duplicate quota still counted. Rebuild when the shape moved.
                int signature = EditorSignature();
                if (_cards != null && signature != _editorSignature)
                    _cards = null;
                _editorSignature = signature;
#endif
                return _cards ??= Flatten();
            }
        }

        public IReadOnlyList<CardSetDefinition> Sets => sets;

        public Card GetRandom()
        {
            IReadOnlyList<Card> cards = Cards;
            return cards.Count == 0 ? null : cards[Random.Range(0, cards.Count)];
        }

        public CardSetDefinition FindSet(string setId)
        {
            foreach (CardSetDefinition set in sets)
            {
                if (set != null && set.SetId == setId)
                    return set;
            }

            return null;
        }

        private void OnDisable() => _cards = null;

#if UNITY_EDITOR
        [System.NonSerialized] private int _editorSignature;

        private void OnValidate() => _cards = null;

        /// <summary>Cheap fingerprint of which sets are listed and how many cards each holds.</summary>
        private int EditorSignature()
        {
            unchecked
            {
                int hash = sets.Count;
                foreach (CardSetDefinition set in sets)
                {
                    hash = hash * 31 + (set == null ? 0 : set.GetInstanceID());
                    hash = hash * 31 + (set == null ? 0 : set.CardCount);
                }

                return hash;
            }
        }
#endif

#if UNITY_EDITOR
        /// <summary>Temporary deep-state dump for the empty-catalog investigation.</summary>
        public string Describe()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(
                $"[CardCatalog] '{name}' instanceID={GetInstanceID()} " +
                $"assetPath='{UnityEditor.AssetDatabase.GetAssetPath(this)}' sets={sets.Count}");

            for (int i = 0; i < sets.Count; i++)
            {
                if (sets[i] == null)
                {
                    sb.AppendLine($"  set[{i}]: NULL");
                    continue;
                }

                int nulls = 0;
                foreach (GameObject prefab in sets[i].Cards)
                {
                    if (prefab == null)
                        nulls++;
                }

                sb.AppendLine(
                    $"  set[{i}] '{sets[i].SetId}' cards={sets[i].Cards.Count} nulls={nulls} " +
                    $"path='{UnityEditor.AssetDatabase.GetAssetPath(sets[i])}'");
            }

            return sb.ToString();
        }
#endif

        private List<Card> Flatten()
        {
            var result = new List<Card>();

            foreach (CardSetDefinition set in sets)
            {
                if (set == null)
                    continue;

                foreach (GameObject prefab in set.Cards)
                {
                    if (prefab == null)
                    {
                        Debug.LogError($"[CardCatalog] Set '{set.SetId}' contains a broken card reference.", set);
                        continue;
                    }

                    if (prefab.TryGetComponent(out Card card))
                        result.Add(card);
                    else
                        Debug.LogError($"[CardCatalog] '{prefab.name}' in set '{set.SetId}' has no Card component.", prefab);
                }
            }

            return result;
        }
    }
}
