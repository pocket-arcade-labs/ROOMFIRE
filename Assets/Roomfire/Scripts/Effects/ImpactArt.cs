using UnityEngine;

namespace Roomfire.Effects
{
    /// <summary>
    /// The effects' materials and models, made by ROOMFIRE ▸ Setup Project (ProjectSetup.EffectArt) and
    /// loaded by name. Materials are assets and not made in code, so their shaders are in the build.
    /// </summary>
    public sealed class ImpactArt : ScriptableObject
    {
        public const string ResourcePath = "Generated/ImpactArt";

        /// <summary>Bullet marks: Roomfire/ImpactDecal with the carved atlas.</summary>
        public Material Marks;
        /// <summary>Dust and smoke: Roomfire/FxParticle with the simulated puff.</summary>
        public Material Puff;
        /// <summary>Light that only adds: sparks and flashes. Its texture is made in code.</summary>
        public Material Spark;
        /// <summary>The Warden's bolt: bright, and still there in front of a white wall.</summary>
        public Material Bolt;
        /// <summary>Broken plaster and wood, and broken armour with a shine.</summary>
        public Material Chip, Shard;
        /// <summary>One armour plate in pieces, for a player who goes down.</summary>
        public GameObject Plates;
        /// <summary>The holes drones knock through the wall, and the pieces of it (tools/art/fx/breach.py).</summary>
        public GameObject BreachModel;
        /// <summary>Behind the wall, seen through the opening only; and the same for a piece in the room.</summary>
        public Material Breach, BreachPiece;
        /// <summary>The two sheets that cut the hole out of the camera's picture, and the cracks round it.</summary>
        public Material BreachOpening, BreachWall, BreachCracks;

        private static ImpactArt _loaded;

        public static ImpactArt Load()
        {
            if (_loaded == null) _loaded = Resources.Load<ImpactArt>(ResourcePath);
            if (_loaded == null) Debug.LogError("[ROOMFIRE] Resources/" + ResourcePath + " is missing (run Setup Project): no impact effects.");
            return _loaded;
        }
    }
}
