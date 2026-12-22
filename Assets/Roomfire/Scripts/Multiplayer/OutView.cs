using Roomfire.Core;
using UnityEngine;

namespace Roomfire.Multiplayer
{
    /// <summary>
    /// What a player who is down sees in the room (spec §5.5). Kill-cam: the killer's last three seconds as a
    /// band along their walk, a ring where the shot came from and a thin line there from the phone. Out for
    /// the round: a ring round the teammate being watched and a line along their aim.
    /// White, not red: the picture is grey while a player is down, and red came out as a dark grey in it.
    /// </summary>
    public sealed class OutView : MonoBehaviour
    {
        /// <summary>The walk is drawn this far under the phone's own path (m), so it is seen from above and has depth.</summary>
        private const float UnderPhone = 0.45f;
        private const float WalkWidth = 0.03f, ThinWidth = 0.012f, RingWidth = 0.025f;
        private const float SpotRadius = 0.3f, MateRadius = 0.4f;
        private const int RingPoints = 32;
        private const float AimReach = 8f;
        /// <summary>The band's strongest see-through white: at its top edge, where the walk ends.</summary>
        private const float BandAlpha = 0.34f;
        private static readonly Color White = new Color(0.95f, 0.95f, 0.93f, 0.95f);

        private readonly V3[] _points = new V3[PathTrail.MaxPoints];
        private readonly Vector3[] _walkAt = new Vector3[PathTrail.MaxPoints];
        private readonly Vector3[] _corners = new Vector3[PathTrail.MaxPoints * 2];
        private readonly Color32[] _tints = new Color32[PathTrail.MaxPoints * 2];
        private readonly Vector3[] _ringAt = new Vector3[RingPoints];
        private readonly Vector3[] _two = new Vector3[2];
        private LineRenderer _walk, _spot, _pointer, _aim;
        private MeshRenderer _band;
        private Mesh _bandMesh;
        private Material _bandMaterial;
        private Vector3 _from;
        private int _count;

        /// <summary>It is known where the shot came from.</summary>
        public bool Known { get; private set; }

        public static OutView Create(Transform parent)
        {
            var go = new GameObject("OutView");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<OutView>();
            v.Build();
            return v;
        }

        private void Build()
        {
            _walk = MpFlow.CreateLine("KillerWalk", transform, White, WalkWidth, PathTrail.MaxPoints, false);
            _walk.widthCurve = AnimationCurve.Linear(0f, 0.3f, 1f, 1f); // it grows towards the shot
            _walk.numCornerVertices = 2;
            _spot = MpFlow.CreateLine("Spot", transform, White, RingWidth, RingPoints, true);
            _pointer = MpFlow.CreateLine("Pointer", transform, White, ThinWidth, 2, false);
            _aim = MpFlow.CreateLine("MateAim", transform, White, ThinWidth, 2, false);

            var band = new GameObject("WalkBand");
            band.transform.SetParent(transform, false);
            _bandMesh = new Mesh { name = "WalkBand" };
            _bandMesh.MarkDynamic();
            var tris = new int[(PathTrail.MaxPoints - 1) * 6];
            for (int i = 0, t = 0; i < PathTrail.MaxPoints - 1; i++)
            {
                int a = i * 2;
                tris[t++] = a; tris[t++] = a + 2; tris[t++] = a + 1;
                tris[t++] = a + 1; tris[t++] = a + 2; tris[t++] = a + 3;
            }
            _bandMesh.vertices = _corners;
            _bandMesh.triangles = tris;
            band.AddComponent<MeshFilter>().sharedMesh = _bandMesh;
            _band = band.AddComponent<MeshRenderer>();
            _bandMaterial = RuntimeMaterials.Transparent("WalkBand", Texture2D.whiteTexture, Color.white, false);
            _bandMaterial.SetFloat("_Cull", 0f); // seen from either side
            _band.sharedMaterial = _bandMaterial;
            _band.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _band.receiveShadows = false;
            _band.enabled = false;
        }

        private void OnDestroy()
        {
            if (_bandMesh != null) Destroy(_bandMesh);
            if (_bandMaterial != null) Destroy(_bandMaterial);
        }

        // ------------------------------------------------------------------ kill-cam

        /// <summary>Takes down the walk of whoever just got the local player, as it is now.</summary>
        public void Remember(RemotePlayer killer, float sharedFloorY)
        {
            _count = killer.Trail.Copy(_points);
            _from = killer.DevicePosition;
            Known = true;
            Vector3 foot = killer.BodyBottom;
            for (int i = 0; i < PathTrail.MaxPoints; i++)
            {
                V3 p = _count > 0 ? _points[Mathf.Min(i, _count - 1)] : default;
                float low = Mathf.Max(sharedFloorY + 0.05f, p.Y - UnderPhone);
                _walkAt[i] = _corners[i * 2] = SharedOrigin.ToWorld(new Vector3(p.X, low, p.Z));
                _corners[i * 2 + 1] = SharedOrigin.ToWorld(new Vector3(p.X, sharedFloorY + 0.01f, p.Z));
                float k = _count > 1 ? Mathf.Clamp01(i / (_count - 1f)) : 0f;
                _tints[i * 2] = new Color(White.r, White.g, White.b, BandAlpha * k);
                _tints[i * 2 + 1] = new Color(White.r, White.g, White.b, BandAlpha * 0.25f * k);
            }
            _bandMesh.vertices = _corners;
            _bandMesh.colors32 = _tints;
            _bandMesh.RecalculateBounds();
            Ring(foot, SpotRadius);
        }

        /// <summary>A turret did it: it stands where it stands, so there is no walk.</summary>
        public void Remember(Vector3 muzzle, Vector3 foot)
        {
            _count = 0;
            _from = muzzle;
            Known = true;
            Ring(foot, SpotRadius);
        }

        public void Forget() => Known = false;

        /// <summary>Every frame of the kill-cam: the line starts at the phone, wherever it is held.</summary>
        public void ShowShot(Transform eye)
        {
            _aim.enabled = false;
            _spot.enabled = _pointer.enabled = Known;
            _walk.enabled = _band.enabled = Known && _count > 1;
            if (!Known) return;
            if (_count > 1)
            {
                _walk.positionCount = _count;
                _walk.SetPositions(_walkAt);
            }
            _two[0] = eye.position + eye.forward * 0.4f - Vector3.up * 0.25f;
            _two[1] = _from;
            _pointer.SetPositions(_two);
        }

        // ------------------------------------------------------------------ out for the round

        /// <summary>Every frame: a ring round <paramref name="mate"/>'s feet and a line to what they aim at.</summary>
        public void Watch(RemotePlayer mate)
        {
            _walk.enabled = _band.enabled = _pointer.enabled = false;
            _spot.enabled = _aim.enabled = mate.Tracked;
            if (!mate.Tracked) return;
            Ring(mate.BodyBottom, MateRadius);
            Vector3 from = mate.DevicePosition, way = mate.DeviceForward;
            float reach = Physics.Raycast(from, way, out var hit, AimReach, 1 << Layers.Room) ? hit.distance : AimReach;
            _two[0] = from + way * Mathf.Min(0.15f, reach);
            _two[1] = from + way * reach;
            _aim.SetPositions(_two);
        }

        public void Hide() => _walk.enabled = _band.enabled = _spot.enabled = _pointer.enabled = _aim.enabled = false;

        private void Ring(Vector3 foot, float radius)
        {
            for (int i = 0; i < RingPoints; i++)
            {
                float t = i * (Mathf.PI * 2f / RingPoints);
                _ringAt[i] = foot + new Vector3(Mathf.Cos(t) * radius, 0.012f, Mathf.Sin(t) * radius);
            }
            _spot.SetPositions(_ringAt);
        }
    }
}
