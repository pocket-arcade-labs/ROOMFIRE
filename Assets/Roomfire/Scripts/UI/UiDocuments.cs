using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI
{
    /// <summary>
    /// Adds a view's UIDocument with a clear error instead of a NullReferenceException.
    /// UIDocument is [DisallowMultipleComponent]: a second one on the same GameObject is refused
    /// (AddComponent logs an error and returns null), which is how build #9 lost Defend the Room,
    /// multiplayer and the pause sheet (DECISIONS 83). Every view therefore lives on its own
    /// GameObject, and this says so if one ever does not.
    /// </summary>
    public static class UiDocuments
    {
        /// <summary>
        /// A new UIDocument on <paramref name="owner"/>'s GameObject with the game's panel settings,
        /// sorting order and the visual tree from Resources/<paramref name="treeResource"/>.
        /// Throws when the GameObject already has a document or the tree is missing from the build.
        /// </summary>
        public static UIDocument Add(Component owner, PanelSettings panel, int sortingOrder, string treeResource)
        {
            var go = owner.gameObject;
            if (go.TryGetComponent<UIDocument>(out _))
                throw new InvalidOperationException(owner.GetType().Name + " needs its own GameObject: '" + go.name +
                                                    "' already has a UIDocument (Unity allows one per GameObject).");
            if (panel == null)
                throw new InvalidOperationException(owner.GetType().Name + ": GameConfig has no PanelSettings.");
            VisualTreeAsset tree = null;
            if (treeResource != null)
            {
                tree = Resources.Load<VisualTreeAsset>(treeResource);
                if (tree == null)
                    throw new InvalidOperationException(owner.GetType().Name + ": Resources/" + treeResource + ".uxml is not in the build.");
            }
            var doc = go.AddComponent<UIDocument>();
            if (doc == null)
                throw new InvalidOperationException(owner.GetType().Name + ": Unity refused a UIDocument on '" + go.name + "'.");
            doc.panelSettings = panel;
            doc.sortingOrder = sortingOrder;
            if (tree != null) doc.visualTreeAsset = tree;
            return doc;
        }

        /// <summary>
        /// Adds a view's own style sheet, Resources/<paramref name="resource"/>.uss. The .uxml beside it has
        /// the same path and carries a style sheet of its own (its inline styles, usually empty), so loading one
        /// StyleSheet by that path can return the wrong one and leave the view unstyled. All of them are added.
        /// </summary>
        public static void AddOwnStyles(VisualElement root, string resource)
        {
            foreach (var sheet in Resources.LoadAll<StyleSheet>(resource)) root.styleSheets.Add(sheet);
        }
    }
}
