using Roomfire.Core;
using UnityEngine;

namespace Roomfire.Enemies
{
    /// <summary>
    /// Tunable data for one PvE enemy type. Health, damage, speed and armour come from the rules core
    /// (EnemyStats, unit-tested); this holds behaviour timing, sizes and presentation.
    /// The model comes from ProjectSetup.EnemyArt; EnemyRig moves its parts.
    /// </summary>
    [CreateAssetMenu(menuName = "ROOMFIRE/Enemy Definition", fileName = "Enemy")]
    public sealed class EnemyDefinition : ScriptableObject
    {
        public EnemyKind Kind;
        public string DisplayName;
        [Tooltip("The imported model (Art/Enemies), set by ROOMFIRE, Setup Project.")]
        public GameObject Prefab;

        [Header("Body")]
        [Tooltip("Collider radius in metres.")] public float Radius = 0.2f;
        [Tooltip("Height of the body centre above the floor (Warden: hover height).")] public float BodyHeight = 0.12f;
        [Tooltip("Portal height in metres; its bottom edge sits at PortalBottom above the floor.")] public float PortalSize = 0.6f;
        public float PortalBottom = 0.1f;
        public int PoolSize = 12;

        [Header("Behaviour")]
        public float TurnSpeedDeg = 540f;
        [Tooltip("Contact / melee reach from the player's body axis.")] public float AttackRange = 0.45f;
        [Tooltip("Wind-up before a melee or shot lands. Visible telegraph.")] public float AttackWindup = 0f;
        public float AttackCooldown = 1f;
        [Tooltip("Warden: orbit radius around the player.")] public float OrbitRadius = 3f;
        [Tooltip("Warden: projectile speed (m/s), slow enough to dodge.")] public float ProjectileSpeed = 3.5f;

        [Header("Audio")]
        public AudioClip Spawn;
        public AudioClip Attack;
        public AudioClip Death;

        public EnemyStats Stats => EnemyStats.For(Kind);

        public static EnemyDefinition CreateDefault(EnemyKind kind)
        {
            var d = CreateInstance<EnemyDefinition>();
            d.Kind = kind;
            d.name = kind.ToString();
            switch (kind)
            {
                case EnemyKind.Skitter:
                    d.DisplayName = "SKITTER";
                    d.Radius = 0.16f; d.BodyHeight = 0.1f; d.PortalSize = 0.55f; d.PortalBottom = 0.05f;
                    d.PoolSize = 12; d.TurnSpeedDeg = 720f; d.AttackRange = 0.45f; d.AttackCooldown = 1.1f;
                    break;
                case EnemyKind.Warden:
                    d.DisplayName = "WARDEN";
                    d.Radius = 0.22f; d.BodyHeight = 1.75f; d.PortalSize = 0.8f; d.PortalBottom = 1.35f;
                    d.PoolSize = 8; d.TurnSpeedDeg = 240f; d.AttackWindup = 0.45f; d.AttackCooldown = 2.4f;
                    d.OrbitRadius = 3f; d.ProjectileSpeed = 3.5f;
                    break;
                case EnemyKind.Breacher:
                    d.DisplayName = "BREACHER";
                    d.Radius = 0.38f; d.BodyHeight = 0.75f; d.PortalSize = 1.9f; d.PortalBottom = 0f;
                    d.PoolSize = 4; d.TurnSpeedDeg = 60f; d.AttackRange = 1.1f; d.AttackWindup = 0.8f; d.AttackCooldown = 2f;
                    break;
            }
            return d;
        }
    }
}
