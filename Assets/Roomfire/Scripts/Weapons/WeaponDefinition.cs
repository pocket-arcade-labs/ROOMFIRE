using Roomfire.Core;
using UnityEngine;

namespace Roomfire.Weapons
{
    /// <summary>Procedural recoil feel for one weapon. Applied to the view model, never to the AR camera.</summary>
    [System.Serializable]
    public struct RecoilProfile
    {
        [Tooltip("Metres the weapon kicks back per shot.")] public float KickBack;
        [Tooltip("Degrees of muzzle climb per shot.")] public float PitchUp;
        [Tooltip("Random yaw per shot, degrees (±).")] public float YawJitter;
        [Tooltip("Random roll per shot, degrees (±).")] public float RollJitter;
        [Tooltip("Spring stiffness of the return.")] public float Stiffness;
        [Tooltip("Spring damping ratio, 1 = critical.")] public float Damping;
        [Tooltip("Crosshair bloom per shot, degrees.")] public float Bloom;

        public static RecoilProfile For(WeaponClass c)
        {
            switch (c)
            {
                case WeaponClass.Sidearm: return new RecoilProfile { KickBack = 0.030f, PitchUp = 4.5f, YawJitter = 1.0f, RollJitter = 2f, Stiffness = 260f, Damping = 0.62f, Bloom = 0.9f };
                case WeaponClass.Smg: return new RecoilProfile { KickBack = 0.016f, PitchUp = 1.6f, YawJitter = 0.9f, RollJitter = 1.2f, Stiffness = 320f, Damping = 0.7f, Bloom = 0.45f };
                case WeaponClass.Shotgun: return new RecoilProfile { KickBack = 0.075f, PitchUp = 9f, YawJitter = 1.5f, RollJitter = 4f, Stiffness = 150f, Damping = 0.55f, Bloom = 2.5f };
                case WeaponClass.Marksman: return new RecoilProfile { KickBack = 0.050f, PitchUp = 6.5f, YawJitter = 0.6f, RollJitter = 2.5f, Stiffness = 190f, Damping = 0.6f, Bloom = 1.4f };
                case WeaponClass.Lmg: return new RecoilProfile { KickBack = 0.022f, PitchUp = 2.0f, YawJitter = 1.3f, RollJitter = 1.5f, Stiffness = 240f, Damping = 0.72f, Bloom = 0.5f };
                default: return new RecoilProfile { KickBack = 0.022f, PitchUp = 2.4f, YawJitter = 0.8f, RollJitter = 1.4f, Stiffness = 280f, Damping = 0.68f, Bloom = 0.55f };
            }
        }
    }

    /// <summary>
    /// Everything about one weapon: rules data (shared with the host) plus presentation.
    /// Missing presentation assets fall back to procedural placeholders at runtime.
    /// </summary>
    [CreateAssetMenu(menuName = "ROOMFIRE/Weapon Definition", fileName = "Weapon")]
    public sealed class WeaponDefinition : ScriptableObject
    {
        public string DisplayName;
        public WeaponStats Stats;
        public RecoilProfile Recoil;

        [Header("View model")]
        [Tooltip("Hands + weapon prefab. Null uses the procedural placeholder.")]
        public GameObject ViewModelPrefab;
        [Tooltip("Camera space, metres. The view is a portrait phone about 25 degrees across, so the weapon sits close to the centre line.")]
        public Vector3 HipPosition = new Vector3(0.065f, -0.125f, 0.21f);
        [Tooltip("Euler degrees (pitch, yaw, roll) at the hip: turned and leaned a little towards the crosshair. Blends to AimRotation when aiming.")]
        public Vector3 HipRotation = new Vector3(-1f, -5f, 5f);
        public Vector3 AimPosition = new Vector3(0f, -0.065f, 0.20f);
        [Tooltip("Euler degrees when aiming: a small pitch that lines the rear and front sights up on the eye.")]
        public Vector3 AimRotation = Vector3.zero;
        public Vector3 MuzzleOffset = new Vector3(0f, 0.035f, 0.42f);
        public Vector3 EjectionPortOffset = new Vector3(0.018f, 0.03f, 0.12f);
        [Range(1f, 2.5f)] public float AimZoom = 1.5f;
        [Tooltip("Model-space palm positions measured on the model, for the rigged hands when they ship.")]
        public Vector3 GripHandPosition = new Vector3(0.006f, -0.07f, -0.03f);
        public Vector3 SupportHandPosition = new Vector3(-0.012f, -0.03f, 0.25f);

        [Header("Effects")]
        public float MuzzleFlashScale = 1f;
        /// <summary>Ejected casing in metres: diameter in x and y, length in z.</summary>
        public Vector3 ShellSize = new Vector3(0.0055f, 0.0055f, 0.022f);
        [Range(0f, 1f)] public float HapticIntensity = 0.6f;
        [Range(0f, 1f)] public float HapticSharpness = 0.8f;

        [Header("Audio (null = placeholder synth)")]
        public AudioClip[] ShotClips;
        public AudioClip TailClip;
        public AudioClip MagOutClip;
        public AudioClip MagInClip;
        public AudioClip BoltClip;
        public AudioClip DryFireClip;

        public int Id => Stats.Id;

        /// <summary>In-memory definition from the engine-free catalog, for a fresh checkout without assets.</summary>
        public static WeaponDefinition CreateRuntimeDefault(int weaponId)
        {
            var d = CreateInstance<WeaponDefinition>();
            d.name = "Runtime_" + WeaponCatalog.DisplayNames[weaponId];
            d.DisplayName = WeaponCatalog.DisplayNames[weaponId];
            d.Stats = WeaponCatalog.Get(weaponId);
            d.Recoil = RecoilProfile.For(d.Stats.Class);
            if (d.Stats.Class == WeaponClass.Sidearm)
            {
                d.HipPosition = new Vector3(0.05f, -0.10f, 0.30f);
                d.MuzzleOffset = new Vector3(0f, 0.03f, 0.2f);
                d.EjectionPortOffset = new Vector3(0.014f, 0.035f, 0.05f);
            }
            if (d.Stats.Class == WeaponClass.Shotgun) d.ShellSize = new Vector3(0.0105f, 0.0105f, 0.055f);
            if (d.Stats.Class == WeaponClass.Marksman) d.AimZoom = 2.2f;
            return d;
        }
    }
}
