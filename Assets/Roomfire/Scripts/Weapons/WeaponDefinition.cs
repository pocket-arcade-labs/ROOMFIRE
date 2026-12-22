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
        [Tooltip("Point the climb turns the weapon about, model space metres (origin at the trigger): the shoulder for a long gun, the wrist for a pistol.")] public Vector3 Pivot;
        [Tooltip("Aiming, the climb turns the weapon about the point on the line of sight this far (m) in front of the eye, by the rear sight, so the front sight climbs over it; 0 keeps Pivot when aiming too.")] public float AimPivotDepth;

        /// <summary>A long gun's stock on the shoulder: 30 cm behind the trigger, 3 cm under it.</summary>
        public static readonly Vector3 ShoulderPivot = new Vector3(0f, -0.03f, -0.30f);
        /// <summary>A pistol's grip hand: the wrist, under and behind the trigger (HandPoses.json grip_R).</summary>
        public static readonly Vector3 WristPivot = new Vector3(0f, -0.055f, -0.13f);
        /// <summary>
        /// A long gun aimed: the turn's pivot moves to the line of sight 12 cm in front of the eye, by the
        /// rear sight. Turned about the shoulder there, 10 cm behind and under the eye, the rear sight and
        /// receiver, a few centimetres from the eye, moved further on screen than the muzzle (0.80-0.96 of
        /// it on the long guns) and aimed fire read as coming from the back again (DECISIONS 105).
        /// </summary>
        public const float SightPivotDepth = 0.12f;

        /// <summary>
        /// Recoil by class. The climb turns the weapon about the shoulder (long guns) or the wrist (the
        /// pistol), so the muzzle rises more than the back of the gun; turned about the trigger, the
        /// receiver and rear sight moved as far as the muzzle or further and the shot read as coming
        /// from the back (DECISIONS 91). Kicks back are 0.4 of what they were; climbs are 1.5 times what they
        /// were on the SMG, rifle and LMG and 1.33 times on the pistol; the shotgun's is 0.83 times its old
        /// 9 degrees (at 1.5 times it jumped 18) and the marksman rifle's is unchanged. Aimed, the long guns
        /// turn about the line of sight by the rear sight instead (<see cref="SightPivotDepth"/>); the
        /// pistol keeps its wrist.
        /// </summary>
        public static RecoilProfile For(WeaponClass c)
        {
            switch (c)
            {
                case WeaponClass.Sidearm: return new RecoilProfile { KickBack = 0.012f, PitchUp = 6.0f, YawJitter = 1.0f, RollJitter = 2f, Stiffness = 260f, Damping = 0.62f, Bloom = 0.9f, Pivot = WristPivot };
                case WeaponClass.Smg: return new RecoilProfile { KickBack = 0.0064f, PitchUp = 2.4f, YawJitter = 0.9f, RollJitter = 1.2f, Stiffness = 320f, Damping = 0.7f, Bloom = 0.45f, Pivot = ShoulderPivot, AimPivotDepth = SightPivotDepth };
                case WeaponClass.Shotgun: return new RecoilProfile { KickBack = 0.030f, PitchUp = 7.5f, YawJitter = 1.5f, RollJitter = 4f, Stiffness = 150f, Damping = 0.55f, Bloom = 2.5f, Pivot = ShoulderPivot, AimPivotDepth = SightPivotDepth };
                case WeaponClass.Marksman: return new RecoilProfile { KickBack = 0.020f, PitchUp = 6.5f, YawJitter = 0.6f, RollJitter = 2.5f, Stiffness = 190f, Damping = 0.6f, Bloom = 1.4f, Pivot = ShoulderPivot, AimPivotDepth = SightPivotDepth };
                case WeaponClass.Lmg: return new RecoilProfile { KickBack = 0.0088f, PitchUp = 3.0f, YawJitter = 1.3f, RollJitter = 1.5f, Stiffness = 240f, Damping = 0.72f, Bloom = 0.5f, Pivot = ShoulderPivot, AimPivotDepth = SightPivotDepth };
                default: return new RecoilProfile { KickBack = 0.008f, PitchUp = 3.6f, YawJitter = 0.8f, RollJitter = 1.4f, Stiffness = 280f, Damping = 0.68f, Bloom = 0.55f, Pivot = ShoulderPivot, AimPivotDepth = SightPivotDepth };
            }
        }
    }

    /// <summary>How a moving part of a weapon built in parts moves (its rig.json "move").</summary>
    public enum PartMotion { Slide, Rotate }

    /// <summary>
    /// One moving part of a weapon built in parts (CorvinAR7), from the "parts" of its rig.json:
    /// pivot and axis in the weapon's model space (Unity axes, metres), travel in metres for a slide
    /// and degrees for a rotation. Path is the part's transform under the view-model prefab's root,
    /// found by node name when Setup Project runs.
    /// </summary>
    [System.Serializable]
    public struct WeaponPart
    {
        public string Name;
        public string Path;
        public PartMotion Motion;
        public Vector3 Pivot;
        public Vector3 Axis;
        public float Travel;
    }

    /// <summary>
    /// Procedural first-person animation amounts for one weapon (DECISIONS 88). The timing is
    /// Roomfire.Core.ViewModelTimeline's; these are the sizes. Offsets are camera space (metres,
    /// euler degrees) applied over the hip/aim pose; hand offsets are the weapon's model space.
    /// </summary>
    [System.Serializable]
    public struct WeaponAnimProfile
    {
        [Tooltip("Weapon offset at the bottom of the reload dip, camera space metres.")] public Vector3 ReloadOffset;
        [Tooltip("Weapon turn at the bottom of the reload dip (pitch, yaw, roll degrees).")] public Vector3 ReloadEuler;
        [Tooltip("Turn per unit of reload jolt (magazine out, seated, bolt home).")] public Vector3 KickEuler;
        [Tooltip("Support hand offset while it is away fetching the magazine (a weapon with no magazine hand pose), model space metres.")] public Vector3 HandAwayOffset;
        [Tooltip("Where the magazine (and hand) go while away, model space metres from the end of the magazine's slide.")] public Vector3 MagazineAwayOffset;
        [Tooltip("Sideways and down bow of the support hand's path between poses, model space metres.")] public Vector3 HandArc;
        [Tooltip("Weapon offset at the height of an inspect, camera space metres.")] public Vector3 InspectOffset;
        [Tooltip("Weapon turn at the height of an inspect (pitch, yaw, roll degrees): shows its side.")] public Vector3 InspectEuler;
        public float InspectSeconds;
        [Tooltip("Pitch of the breathing, degrees.")] public float BreathPitch;
        [Tooltip("Curl of the trigger finger's middle joint at full squeeze, degrees.")] public float TriggerCurl;
        [Tooltip("Seconds from hip to aim (and back): a heavier weapon, or one that travels further to the eye, is slower.")] public float AimSeconds;

        public bool IsSet => InspectSeconds > 0f;

        public static WeaponAnimProfile For(WeaponClass c)
        {
            // Landscape hip poses keep the weapon low against the bottom edge (DECISIONS 85), so a reload
            // or an inspect brings it up and in towards the centre to be seen. Tuned on fp_preview
            // --anim renders (tools/art/blender/fp_anim.py mirrors these numbers).
            // A long gun's reload brings it up, in, cants it right (top to the right) and turns it left: its
            // magazine well, the gun hand on the grip and the support hand at the magazine are in the lower
            // third of the screen rather than under its edge. Tipped the other way (the old 22-24 degree
            // roll, 5 cm up), the five without moving parts showed no hand at all mid-reload (DECISIONS 105).
            var p = new WeaponAnimProfile
            {
                ReloadOffset = new Vector3(-0.10f, 0.10f, 0.06f),
                ReloadEuler = new Vector3(-2f, -14f, -30f),
                KickEuler = new Vector3(-2.5f, 0f, 1.5f),
                HandAwayOffset = new Vector3(-0.06f, -0.24f, -0.10f),
                MagazineAwayOffset = new Vector3(-0.07f, -0.20f, -0.06f),
                HandArc = new Vector3(-0.025f, -0.05f, 0f),
                // An inspect keeps both hands on (DECISIONS 111) and turns the muzzle 25 degrees left to
                // show the weapon's right side. The old 55 degrees the other way swung the support forearm's
                // open sleeve end into the frame once the hand stayed on the handguard.
                InspectOffset = new Vector3(-0.08f, 0.06f, 0.03f),
                InspectEuler = new Vector3(-4f, -25f, -6f),
                InspectSeconds = 2.6f,
                BreathPitch = 0.35f,
                TriggerCurl = 9f,
                // Hip to eye is 0.22-0.34 m on the long guns at the 19.5:9 hip poses; 0.18 s for all of
                // them snapped the heavy ones up.
                AimSeconds = 0.22f,
            };
            switch (c)
            {
                case WeaponClass.Sidearm:
                    p.ReloadOffset = new Vector3(-0.02f, 0.04f, -0.02f);
                    p.ReloadEuler = new Vector3(-8f, -6f, 18f);
                    // 40 degrees, not 55: with both hands on, 55 brought the support sleeve end into the frame.
                    p.InspectEuler = new Vector3(-4f, 40f, -8f);
                    p.InspectOffset = new Vector3(-0.06f, 0.07f, -0.04f);
                    p.InspectSeconds = 2.2f;
                    p.TriggerCurl = 11f;
                    p.AimSeconds = 0.18f;
                    break;
                // The weapons without moving reload parts send the support hand to their magazine hand pose
                // (the shotgun's loading port, the LMG's feed tray; HandPoses.json). Their HandAwayOffset is
                // the fallback for a weapon of the class that has no such pose: the hand drops off the screen.
                case WeaponClass.Smg:
                    p.HandAwayOffset = new Vector3(-0.03f, -0.12f, -0.07f);
                    p.AimSeconds = 0.2f;
                    break;
                case WeaponClass.Marksman:
                    p.HandAwayOffset = new Vector3(-0.03f, -0.09f, -0.12f);
                    p.AimSeconds = 0.24f;
                    break;
                case WeaponClass.Shotgun:
                    p.HandAwayOffset = new Vector3(-0.02f, -0.07f, -0.24f);
                    p.InspectSeconds = 3f;
                    break;
                case WeaponClass.Lmg:
                    // Less far up and further out: raised like the others the LMG filled a third of the screen.
                    p.ReloadOffset = new Vector3(-0.08f, 0.08f, 0.10f);
                    p.HandAwayOffset = new Vector3(-0.05f, -0.06f, -0.26f);
                    p.InspectSeconds = 3f;
                    p.AimSeconds = 0.25f;
                    break;
            }
            return p;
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
        [Tooltip("Resources path of the weapon's view-model art (a WeaponViewArt: model and material), loaded only while the weapon is equipped or about to be (ViewModelArt, DECISIONS 119). Setup Project writes it.")]
        public string ViewArtResource;
        [Tooltip("A model the definition holds itself (tests, hand-made weapons): loaded whenever the config is, so Setup Project leaves it empty and sets ViewArtResource. Both empty: the procedural placeholder.")]
        public GameObject ViewModelPrefab;
        [Tooltip("Scale of the model about the trigger (WeaponSettings size). Setup Project scales the measured points with it.")]
        public float ViewScale = 1f;
        [Tooltip("Camera space, metres, where the trigger sits, framed for a 19.5:9 landscape phone, 30 degrees top to bottom: the trigger is below the bottom edge on the right, so the weapon comes up from the lower right corner seen mostly from its left side (fp_camera.py solves it from a place on the screen; rig files carry each weapon's). The default is fp_camera's long-gun target.")]
        public Vector3 HipPosition = new Vector3(0.2427f, -0.1651f, 0.44f);
        [Tooltip("Euler degrees (pitch, yaw, roll) at the hip: turned in about 9 degrees so the barrel and handguard read side-on, and nose up about 5 so the barrel's line on the screen runs through the crosshair and the tracer leaves the muzzle along it. Blends to AimRotation when aiming.")]
        public Vector3 HipRotation = new Vector3(-5.5f, -9f, 4f);
        public Vector3 AimPosition = new Vector3(0f, -0.065f, 0.20f);
        [Tooltip("Euler degrees when aiming: a small pitch that lines the rear and front sights up on the eye.")]
        public Vector3 AimRotation = Vector3.zero;
        public Vector3 MuzzleOffset = new Vector3(0f, 0.035f, 0.42f);
        public Vector3 EjectionPortOffset = new Vector3(0.018f, 0.03f, 0.12f);
        [Range(1f, 2.5f)] public float AimZoom = 1.5f;
        [Tooltip("Model-space palm positions measured on the model.")]
        public Vector3 GripHandPosition = new Vector3(0.006f, -0.07f, -0.03f);
        public Vector3 SupportHandPosition = new Vector3(-0.012f, -0.03f, 0.25f);
        [Tooltip("First-person hands and their solved poses (Art/Hands). Null or no pose for this weapon: no hands.")]
        public HandRig Hands;
        [Tooltip("Moving parts (rig.json parts), set by Setup Project. Empty: the weapon moves as one piece.")]
        public WeaponPart[] Parts = new WeaponPart[0];
        public WeaponAnimProfile Anim = WeaponAnimProfile.For(WeaponClass.AssaultRifle);

        [Header("Effects")]
        [Tooltip("This weapon's flash size on top of its class's (Roomfire.Core.MuzzleFlash.Scale, which makes up for how deep the heavy guns sit): 1 for the class size.")]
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
            d.Anim = WeaponAnimProfile.For(d.Stats.Class);
            if (d.Stats.Class == WeaponClass.Sidearm)
            {
                d.HipPosition = new Vector3(0.1268f, -0.0766f, 0.52f);
                d.HipRotation = new Vector3(-3f, -11f, 4f);
                d.MuzzleOffset = new Vector3(0f, 0.03f, 0.2f);
                d.EjectionPortOffset = new Vector3(0.014f, 0.035f, 0.05f);
            }
            if (d.Stats.Class == WeaponClass.Shotgun) d.ShellSize = new Vector3(0.0105f, 0.0105f, 0.055f);
            if (d.Stats.Class == WeaponClass.Marksman) d.AimZoom = 2.2f;
            return d;
        }
    }
}
