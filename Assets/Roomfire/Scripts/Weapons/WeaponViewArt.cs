using UnityEngine;

namespace Roomfire.Weapons
{
    /// <summary>
    /// One weapon's view-model art, kept apart from its <see cref="WeaponDefinition"/> so the game config
    /// does not hold it (DECISIONS 119): Setup Project writes one per built weapon to
    /// Resources/ViewModels/&lt;Art&gt;.asset and the definition names it (ViewArtResource).
    /// <see cref="ViewModelArt"/> loads it when the weapon is equipped or about to be, and lets Unity free
    /// it (model, material, 4K maps) when the weapon is no longer kept.
    /// </summary>
    public sealed class WeaponViewArt : ScriptableObject
    {
        [Tooltip("The imported weapon model with its Roomfire/Weapon material.")]
        public GameObject Prefab;
    }
}
