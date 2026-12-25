using System;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI
{
    /// <summary>
    /// Adds a view's UIDocument with a clear error instead of a NullReferenceException.
    /// UIDocument is [DisallowMultipleComponent]: a second one on the same GameObject is refused
    /// (AddComponent logs an error and returns null), which is how build #9 lost Defend the Room,
    /// multiplayer and the pause sheet (DECISIONS 83). A document under another one's GameObject is laid
    /// out in that one's flow, below its content and off the screen (DECISIONS 159). Every view therefore
    /// lives on its own GameObject with no document above it, and this says so if one ever does not.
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
            if (go.transform.parent != null && go.transform.parent.GetComponentInParent<UIDocument>(true) != null)
                throw new InvalidOperationException(owner.GetType().Name + ": '" + go.name + "' is under another UIDocument, which would lay it out off the screen.");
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
            Fit(panel);
            doc.panelSettings = panel;
            doc.sortingOrder = sortingOrder;
            if (tree != null) doc.visualTreeAsset = tree;
            return doc;
        }

        /// <summary>Draws the screens as large as fits this one (<see cref="UiScale"/>). Once a frame: a phone can be unfolded at any time.</summary>
        public static void Fit(PanelSettings panel)
        {
            var target = panel.targetTexture;
            float match = target != null ? UiScale.Match(target.width, target.height) : UiScale.Match(Screen.width, Screen.height);
            if (panel.match != match) panel.match = match;
        }
    }
}
