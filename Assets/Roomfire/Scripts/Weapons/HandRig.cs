using UnityEngine;

namespace Roomfire.Weapons
{
    /// <summary>
    /// One solved hand pose for one weapon (an entry of Art/Hands/HandPoses.json, DECISIONS 87): the
    /// forearm's head position and every bone's delta rotation, both in the weapon's model space.
    /// A bone's posed rotation relative to the hands' root is Delta * its bind-pose rotation.
    /// </summary>
    [System.Serializable]
    public sealed class HandPose
    {
        public int WeaponId;
        public string Key;
        public bool Left;
        [Tooltip("Rig part the pose moves with (e.g. magazine), empty for the weapon itself.")]
        public string Follows;
        public Vector3 Forearm;
        [Tooltip("Per bone of HandRig.Bones; identity for the other hand's bones.")]
        public Quaternion[] Delta;
    }

    /// <summary>
    /// The first-person hands (FPHands.fbx) and every weapon's solved poses, written by Setup Project
    /// from Art/Hands/HandPoses.json so nothing parses JSON at runtime. Bones are listed parents first.
    /// </summary>
    [CreateAssetMenu(menuName = "ROOMFIRE/Hand Rig", fileName = "HandRig")]
    public sealed class HandRig : ScriptableObject
    {
        public const string GripRight = "grip_R";
        public const string SupportLeft = "support_L";
        public const string ReloadMagazine = "reload_magazine_L";
        public const string ReloadCharge = "reload_charge_L";

        [Tooltip("FPHands.fbx: a generic rig with its bone transforms kept (ArtImportRules).")]
        public GameObject Prefab;
        public string[] Bones = new string[0];
        [Tooltip("Index of each bone's parent in Bones, -1 for a forearm (the root of a hand).")]
        public int[] Parents = new int[0];
        public bool[] LeftSide = new bool[0];
        public HandPose[] Poses = new HandPose[0];

        /// <summary>Index into <see cref="Poses"/>, or -1.</summary>
        public int FindPose(int weaponId, string key)
        {
            for (int i = 0; i < Poses.Length; i++)
                if (Poses[i].WeaponId == weaponId && Poses[i].Key == key) return i;
            return -1;
        }

        /// <summary>Index into <see cref="Bones"/>, or -1.</summary>
        public int FindBone(string name)
        {
            for (int i = 0; i < Bones.Length; i++)
                if (Bones[i] == name) return i;
            return -1;
        }
    }
}
