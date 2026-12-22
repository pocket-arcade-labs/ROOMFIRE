using System.Collections.Generic;
using UnityEngine;

namespace Roomfire.Weapons
{
    /// <summary>
    /// The first-person hands (Art/Hands/FPHands) on the weapon's solved grip poses (DECISIONS 87, 88).
    /// One instance under the view-model root, beside the weapon model, so it rides every recoil, sway,
    /// aim and reload offset the weapon gets. Each frame the gun hand takes its grip pose with the
    /// trigger finger squeezing, and the support hand blends between its handguard, magazine and
    /// charging-handle poses (following the part it holds) as <see cref="WeaponAnimator"/> says.
    /// Bone rotations relative to the hands' root are Delta * bind-pose rotation; the forearm also
    /// takes the pose's position. No allocations per frame.
    /// </summary>
    public sealed class ViewModelHands : MonoBehaviour
    {
        // Trigger-finger curl share per joint (of WeaponAnimProfile.TriggerCurl, the middle joint).
        private static readonly string[] TriggerBones = { "index_01_R", "index_02_R", "index_03_R" };
        private static readonly float[] TriggerShare = { 0.45f, 1f, 0.7f };

        private Transform _modelRoot;
        private HandRig _rig;
        private GameObject _instance;
        private Transform _root;
        private Transform[] _bones = new Transform[0];
        private Quaternion[] _rest = new Quaternion[0];
        private Quaternion[] _blend = new Quaternion[0];
        private Quaternion[] _final = new Quaternion[0];
        private float[] _curl = new float[0];
        private bool _ready;
        private Renderer _leftMesh;

        private HandPose _grip, _support, _magazine, _charge;

        /// <summary>True while hands are shown for the equipped weapon.</summary>
        public bool Active => _ready && _instance != null && _instance.activeSelf;

        public void Init(Transform modelRoot) => _modelRoot = modelRoot;

        /// <summary>
        /// Shows the hands on <paramref name="def"/>'s poses, or hides them when the weapon has no hand rig,
        /// no art (placeholder view model) or no grip pose. Instantiates FPHands the first time only.
        /// The poses are in the weapon's model space, so the hands' root takes the spawned model's root
        /// transform (identity for an FBX imported with the axis conversion baked in).
        /// </summary>
        public void Bind(WeaponDefinition def, GameObject model, bool hasArt)
        {
            var rig = def != null && hasArt ? def.Hands : null;
            int grip = rig != null ? rig.FindPose(def.Id, HandRig.GripRight) : -1;
            if (rig == null || rig.Prefab == null || grip < 0)
            {
                if (_instance != null) _instance.SetActive(false);
                return;
            }
            if (rig != _rig) Build(rig);
            if (!_ready) return;
            _grip = rig.Poses[grip];
            _support = FindPose(rig, def.Id, HandRig.SupportLeft);
            _magazine = FindPose(rig, def.Id, HandRig.ReloadMagazine);
            _charge = FindPose(rig, def.Id, HandRig.ReloadCharge);
            if (model != null)
            {
                var m = model.transform;
                _root.localPosition = m.localPosition;
                _root.localRotation = m.localRotation;
                _root.localScale = m.localScale;
                if (m.localPosition.sqrMagnitude > 1e-8f || Quaternion.Angle(m.localRotation, Quaternion.identity) > 0.01f
                    || (m.localScale - Vector3.one).sqrMagnitude > 1e-6f)
                    Debug.LogWarning("[ROOMFIRE] " + def.name + " view model root is not identity (" + m.localPosition + ", "
                                     + m.localRotation.eulerAngles + ", " + m.localScale + "); hands follow it.");
            }
            _instance.SetActive(true);
            // Without a support pose the left hand would hang in its bind pose in front of the camera.
            if (_leftMesh != null) _leftMesh.enabled = _support != null;
        }

        private static HandPose FindPose(HandRig rig, int weaponId, string key)
        {
            int i = rig.FindPose(weaponId, key);
            return i >= 0 ? rig.Poses[i] : null;
        }

        private void Build(HandRig rig)
        {
            if (_instance != null) Destroy(_instance);
            _rig = rig;
            _leftMesh = null;
            _ready = false;
            _instance = Instantiate(rig.Prefab, _modelRoot, false);
            _instance.name = "FPHands";
            _root = _instance.transform;
            _root.localPosition = Vector3.zero;
            _root.localRotation = Quaternion.identity;
            _root.localScale = Vector3.one;
            PlaceholderViewModel.SetLayerRecursive(_instance, Layers.ViewModel);
            // The generic-rig import adds an Animator; it has no controller and must never write the bones.
            var animator = _instance.GetComponent<Animator>();
            if (animator != null) animator.enabled = false;

            int n = rig.Bones.Length;
            _bones = new Transform[n];
            _rest = new Quaternion[n];
            _blend = new Quaternion[n];
            _final = new Quaternion[n];
            _curl = new float[n];
            var byName = new Dictionary<string, Transform>();
            foreach (var t in _instance.GetComponentsInChildren<Transform>(true))
                if (!byName.ContainsKey(t.name)) byName.Add(t.name, t);
            var restKnown = new bool[n];
            Matrix4x4 rootFromWorld = _root.worldToLocalMatrix;
            for (int i = 0; i < n; i++)
            {
                if (!byName.TryGetValue(rig.Bones[i], out _bones[i]))
                {
                    Debug.LogWarning("[ROOMFIRE] FPHands has no bone " + rig.Bones[i] + "; hands hidden.");
                    _instance.SetActive(false);
                    return;
                }
            }

            // Bind-pose rotations from the skins (bindpose = bone.worldToLocal * renderer.localToWorld at
            // bind), so they are right whatever pose the imported transforms happen to be in.
            int fromBindposes = 0;
            foreach (var smr in _instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                smr.receiveShadows = false;
                // Poses move the forearms far from the bind pose. Rather than recomputing bounds on the CPU
                // every frame (updateWhenOffscreen), a fixed box: 1.6 m across about the root bone (or the
                // renderer) holds both arms in any pose, and the view model is always on screen anyway.
                smr.updateWhenOffscreen = false;
                smr.localBounds = new Bounds(Vector3.zero, Vector3.one * 1.6f);
                if (smr.name == "Hand_L") _leftMesh = smr;
                RuntimeMaterials.PrepareWeaponRenderer(smr);
                var mesh = smr.sharedMesh;
                if (mesh == null) continue;
                var skinBones = smr.bones;
                var bindposes = mesh.bindposes;
                Matrix4x4 rootFromRenderer = rootFromWorld * smr.transform.localToWorldMatrix;
                for (int k = 0; k < skinBones.Length && k < bindposes.Length; k++)
                {
                    int i = System.Array.IndexOf(_bones, skinBones[k]);
                    if (i < 0 || restKnown[i]) continue;
                    Matrix4x4 m = rootFromRenderer * bindposes[k].inverse;
                    _rest[i] = Quaternion.LookRotation(m.GetColumn(2), m.GetColumn(1));
                    restKnown[i] = true;
                    fromBindposes++;
                }
            }
            for (int i = 0; i < n; i++)
                if (!restKnown[i]) _rest[i] = Quaternion.Inverse(_root.rotation) * _bones[i].rotation;
            // One line per build, so a wrong pose on a device or in CI can be traced to its rest rotations.
            Debug.Log("[ROOMFIRE] FPHands: " + fromBindposes + " of " + n + " bone rests from bind poses, "
                      + (n - fromBindposes) + " from the imported transforms.");

            for (int j = 0; j < TriggerBones.Length; j++)
            {
                int i = rig.FindBone(TriggerBones[j]);
                if (i >= 0) _curl[i] = TriggerShare[j];
            }
            _ready = true;
        }

        /// <summary>Poses both hands for this frame. Call after the view-model root has its pose.</summary>
        public void Apply(WeaponAnimator anim)
        {
            if (!Active || _grip == null) return;
            var r = anim.Reload;
            var a = anim.Profile;
            Quaternion rootRot = _root.rotation;

            // Gun hand: grip pose, trigger finger squeezing with the trigger.
            float curl = a.TriggerCurl * anim.Trigger;
            PoseHand(false, _grip, null, 0f, null, 0f, Vector3.zero, curl, rootRot);

            // Support hand: handguard -> magazine -> charging handle, each following the part it holds;
            // the path between poses bows down and out so the hand passes under the weapon, not through it.
            // Without moving parts the hand closes on the magazine (its pose follows nothing) for the whole
            // reload, or, on a weapon with no magazine pose, drops out of view (DECISIONS 108). In an
            // inspect it stays on the handguard and turns with the weapon (DECISIONS 111).
            if (_support == null) return;
            float toMag = _magazine != null ? (anim.PartsReload ? r.HandToMagazine : r.HandAway) : 0f;
            toMag *= anim.SupportFree;
            // The third pose is a charging handle's, or on a belt-fed gun its feed cover's. While the hand is on
            // it the magazine blend under it changes unseen, so it must not bow the hand off the part it holds.
            float toCharge = _charge != null ? Mathf.Max(r.HandToCharge, r.HandToCover) : 0f;
            Vector3 arc = a.HandArc * (Mathf.Sin(toMag * Mathf.PI) * (1f - toCharge) + Mathf.Sin(toCharge * Mathf.PI));
            Vector3 away = _magazine == null ? a.HandAwayOffset * (anim.PartsReload ? r.HandToMagazine : r.HandAway) : Vector3.zero;
            // On a pump gun the hand works the forend: it rides with it while it holds it.
            away += anim.ForendDisplacement * (1f - toMag);
            PoseHand(true, _support, _magazine, toMag, _charge, toCharge, arc + away, 0f, rootRot, anim);
        }

        private void PoseHand(bool left, HandPose a, HandPose b, float wb, HandPose c, float wc, Vector3 offset,
                          float curl, Quaternion rootRot, WeaponAnimator anim = null)
        {
            Vector3 forearm = a.Forearm;
            if (b != null && wb > 0f) forearm = Vector3.LerpUnclamped(forearm, b.Forearm + Follow(b, anim), wb);
            if (c != null && wc > 0f) forearm = Vector3.LerpUnclamped(forearm, c.Forearm + Follow(c, anim), wc);
            forearm += offset;

            var bones = _rig.Bones;
            var parents = _rig.Parents;
            var sides = _rig.LeftSide;
            for (int i = 0; i < bones.Length; i++)
            {
                if (sides[i] != left) continue;
                Quaternion d = a.Delta[i];
                if (b != null && wb > 0f) d = Quaternion.Slerp(d, b.Delta[i], wb);
                if (c != null && wc > 0f) d = Quaternion.Slerp(d, c.Delta[i], wc);
                _blend[i] = d;
                int p = parents[i];
                // Joints below a curled one stay attached: final = final_parent * local (* curl).
                _final[i] = p >= 0 ? _final[p] * (Quaternion.Inverse(_blend[p]) * d) : d;
                if (_curl[i] > 0f && curl != 0f)
                {
                    // Flex about the hands root's +x as it lies in the bind pose (final * curl * rest: the curl
                    // turns the bind-pose bone before the pose's delta). In the bind pose the fingers lie along
                    // +z, palm down, so a positive turn about +x takes +z towards -y: the finger closes.
                    _final[i] = _final[i] * Quaternion.AngleAxis(curl * _curl[i], Vector3.right);
                }
                _bones[i].rotation = rootRot * _final[i] * _rest[i];
                if (p < 0) _bones[i].position = _root.TransformPoint(forearm);
            }
        }

        private static Vector3 Follow(HandPose pose, WeaponAnimator anim)
        {
            if (anim == null || string.IsNullOrEmpty(pose.Follows)) return Vector3.zero;
            if (pose.Follows == "magazine") return anim.MagazineDisplacement;
            if (pose.Follows == "charging_handle") return anim.ChargeDisplacement;
            if (pose.Follows == "feed_cover") return anim.CoverDisplacement;
            return Vector3.zero;
        }
    }
}
