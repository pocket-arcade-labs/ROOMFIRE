using UnityEngine;

namespace Roomfire.Multiplayer
{
    /// <summary>
    /// What stands in the room in a match (DECISIONS 142), made by ROOMFIRE ▸ Setup Project (ProjectSetup.MatchGear)
    /// and loaded by name when a match is set up, so the other modes do not carry it.
    /// </summary>
    public sealed class GearArt : ScriptableObject
    {
        public const string ResourcePath = "Generated/GearArt";

        /// <summary>The turret, in the parts that move (tools/art/blender/drones/gear.py).</summary>
        public GameObject Sentry;
        /// <summary>A flag's stand and pole, a fallen player's tags, the charge; each a part with its origin where the game holds it.</summary>
        public GameObject Objectives;
        /// <summary>The flags' cloth with their marks in grey, tinted by the team's colour (tools/art/fx/cloth.py).</summary>
        public Material Cloth;

        private static GearArt _loaded;

        public static GearArt Load()
        {
            if (_loaded == null) _loaded = Resources.Load<GearArt>(ResourcePath);
            if (_loaded == null) Debug.LogError("[ROOMFIRE] Resources/" + ResourcePath + " is missing (run Setup Project): no turret, flags, tags or charge.");
            return _loaded;
        }

        /// <summary>A copy of one part of <paramref name="model"/> under <paramref name="parent"/>, with its own origin there.</summary>
        public static Transform Part(GameObject model, string name, Transform parent)
        {
            var part = model.transform.Find(name);
            if (part == null) throw new System.InvalidOperationException(model.name + " has no part " + name);
            var copy = Instantiate(part.gameObject, parent).transform;
            copy.name = name;
            copy.localPosition = Vector3.zero;
            return copy;
        }
    }
}
