using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Roomfire.EditorTools
{
    /// <summary>
    /// ROOMFIRE ▸ UI v2 ▸ Open Component Gallery: a new untitled scene with a camera and one
    /// RfGalleryHost, ready to press Play (or to save and add to a review build). The host is added
    /// by name because Roomfire.Editor does not reference the v2 assembly.
    /// </summary>
    public static class UiV2GalleryScene
    {
        public const string HostType = "Roomfire.UI.V2.RfGalleryHost, Roomfire.UI.V2";

        [MenuItem("ROOMFIRE/UI v2/Open Component Gallery", priority = 21)]
        public static void Open()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            UiV2FontSetup.Build(false);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            var type = Type.GetType(HostType);
            if (type == null)
            {
                Debug.LogError("[ROOMFIRE] " + HostType + " not found: is Roomfire.UI.V2 compiled?");
                return;
            }
            var go = new GameObject("UI v2 Component Gallery");
            go.AddComponent(type);
            SceneManager.MoveGameObjectToScene(go, scene);
            Selection.activeGameObject = go;
            Debug.Log("[ROOMFIRE] Component gallery scene ready: press Play. Tap a page title for the next page.");
        }
    }
}
