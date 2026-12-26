using System.Collections.Generic;
using Unity.Collections;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace Roomfire.CameraRig
{
    /// <summary>A usable wall: a vertical surface with its frame (right, up, normal into the room).</summary>
    public struct RoomWall
    {
        public Vector3 Center;
        public Vector3 Normal;
        public Vector3 Right;
        public float HalfWidth;
        public float HalfHeight;
        /// <summary>No drone breaks through here: a window of the photographed room.</summary>
        public bool StaysWhole;
    }

    /// <summary>
    /// Finds the floor and walls (spec §4): AR plane detection (horizontal + vertical) until one floor
    /// and two walls are found or 20 s pass (<see cref="RoomScan"/>). Planes are kept on the Room layer with colliders so shots
    /// hit them (impact decals) but are not drawn once scanning ends: their renderers are switched off
    /// with forceRenderingOff, which ARPlaneMeshVisualizer leaves alone (it sets Renderer.enabled every
    /// frame). In the virtual room (<see cref="ArRig.UseVirtualRoom"/>, and always in a browser) nothing is
    /// looked for: the photographed room (<see cref="PhotoRoom"/>) is measured already. In the editor,
    /// without AR, a plain one of 5 x 5 m stands in for it. The player's own room as a page's camera shows it
    /// (<see cref="PageCamera"/>) cannot be measured: four walls of that size stand unseen round the player.
    /// </summary>
    public sealed class RoomScanner : MonoBehaviour
    {
        public const float MinWallWidth = 0.6f;
        public const float MinWallHeight = 0.5f;
        public const float MinFloorArea = 0.5f;
        /// <summary>Floor assumed below the camera when none was found (standing eye height).</summary>
        public const float AssumedEyeHeight = 1.45f;

        private ArRig _rig;
        private ARPlaneManager _planes;
        private Material _scanMaterial;
        private GameObject _virtualRoom, _unseenRoom;
        // Found before the player went into the virtual room. After it the phone begins anew, and takes these away only some frames later.
        private readonly HashSet<TrackableId> _past = new HashSet<TrackableId>();
        private readonly RoomScan _scan = new RoomScan();
        private float _nextPoll;
        private bool _scanning;

        public readonly List<RoomWall> Walls = new List<RoomWall>(16);
        public float FloorY { get; private set; }
        public bool HasFloor { get; private set; }
        public bool IsScanning => _scanning;
        public bool IsReady { get; private set; }
        public float ScanProgress => Mathf.Clamp01(((HasFloor ? 1f : 0f) + Mathf.Min(Walls.Count, RoomScan.WallsWanted)) / (1f + RoomScan.WallsWanted));
        public float ScanTimeLeft => (float)_scan.TimeLeft;
        /// <summary>What the scan asks the player for now.</summary>
        public ScanStep ScanStep => _scan.Step;

        public void Init(ArRig rig)
        {
            _rig = rig;
            _scanMaterial = RuntimeMaterials.Transparent("ScanSurface", ScanGridTexture.Get(), new Color(0.95f, 0.95f, 0.92f, 0.35f), false);
            if (!rig.IsAr) return;

            // Plane template: kept under an inactive holder so the template itself never runs.
            var holder = new GameObject("PlaneTemplateHolder");
            holder.transform.SetParent(transform, false);
            holder.SetActive(false);
            var template = new GameObject("ARPlane");
            template.transform.SetParent(holder.transform, false);
            template.layer = Layers.Room;
            template.AddComponent<ARPlane>();
            template.AddComponent<MeshFilter>();
            var mr = template.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _scanMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            template.AddComponent<MeshCollider>();
            template.AddComponent<ARPlaneMeshVisualizer>();

            var origin = rig.Origin.gameObject;
            origin.SetActive(false); // add the manager with its prefab set before it enables
            _planes = origin.AddComponent<ARPlaneManager>();
            _planes.planePrefab = template;
            _planes.requestedDetectionMode = PlaneDetectionMode.Horizontal | PlaneDetectionMode.Vertical;
            // Disabled while the origin is inactive, so plane detection never starts at boot: it
            // attaches in BeginScan, after the AR session runs, and takes the subsystem live then.
            _planes.enabled = false;
            origin.SetActive(true);
        }

        public void BeginScan()
        {
            Walls.Clear();
            HasFloor = false;
            IsReady = false;
            _scan.Begin();
            _nextPoll = 0f;
            _scanning = true;
            if (_planes != null && !_rig.InVirtualRoom)
            {
                _planes.enabled = true;
                SetPlanesVisible(true);
            }
            else BuildVirtualRoom();
        }

        /// <summary>
        /// Finds planes without a scan and without showing them (Cam Mode, matches): walls and floor for the
        /// marks shots leave, and the height chips fall to.
        /// </summary>
        public void BeginQuiet()
        {
            Walls.Clear();
            HasFloor = false;
            IsReady = false;
            _scanning = false;
            _nextPoll = 0f;
            if (_planes != null && !_rig.InVirtualRoom)
            {
                SetPlanesVisible(false);
                _planes.enabled = true;
            }
            else BuildVirtualRoom();
        }

        /// <summary>Stops showing scan surfaces. Detection keeps running so walls found later still count.</summary>
        public void EndScan()
        {
            _scanning = false;
            IsReady = true;
            if (!HasFloor)
            {
                FloorY = _rig.WorldCamera.transform.position.y - AssumedEyeHeight;
                HasFloor = true;
            }
            SetPlanesVisible(false);
        }

        /// <summary>Hides AR planes and stops detection (leaving PvE).</summary>
        public void Stop()
        {
            _scanning = false;
            IsReady = false;
            if (_planes != null)
            {
                SetPlanesVisible(false);
                _planes.enabled = false;
            }
            if (_virtualRoom != null) _virtualRoom.SetActive(false);
            if (_unseenRoom != null) _unseenRoom.SetActive(false);
            if (_rig.Page != null) _rig.Page.Show(false);
        }

        // An exception here would repeat every frame: it switches this off once and is listed on the boot overlay.
        private void Update()
        {
            try { UpdateFrame(); }
            catch (System.Exception e) { BootDiagnostics.FrameFault(this, "RoomScanner.Update", e); }
        }

        private void UpdateFrame()
        {
            if (_planes == null || !_planes.enabled) return;
            if (Time.unscaledTime >= _nextPoll)
            {
                _nextPoll = Time.unscaledTime + 0.25f;
                Collect();
            }
            if (_scanning && _scan.Tick(_rig.KnowsRoom, _rig.Trouble, HasFloor, Walls.Count, Time.deltaTime)) EndScan();
        }

        private void Collect()
        {
            Walls.Clear();
            float camY = _rig.WorldCamera.transform.position.y;
            float bestFloor = 0f, floorY = FloorY;
            foreach (var plane in _planes.trackables)
            {
                Show(plane, _scanning); // one found since the last look is drawn: a copy does not take that over from its template
                if (plane.subsumedBy != null || _past.Contains(plane.trackableId)) continue;
                var size = plane.size;
                if (plane.alignment == PlaneAlignment.HorizontalUp)
                {
                    float score = FloorScore(camY - plane.center.y, size.x * size.y);
                    if (score > bestFloor)
                    {
                        bestFloor = score;
                        floorY = plane.center.y;
                    }
                }
                else if (plane.alignment == PlaneAlignment.Vertical)
                {
                    var t = plane.transform;
                    var wall = Measure(t.position, t.rotation, _rig.WorldCamera.transform.position, plane.boundary, plane.centerInPlaneSpace, size);
                    if (wall.HalfWidth * 2f >= MinWallWidth && wall.HalfHeight * 2f >= MinWallHeight) Walls.Add(wall);
                }
            }
            if (bestFloor > 0f) { FloorY = floorY; HasFloor = true; }
        }

        /// <summary>
        /// How much speaks for a surface being the floor: the larger and the lower it is. Half a metre higher, as a bed or a
        /// sofa, it has to be three times as large. Nothing speaks for a table, which is too near to the eye, or for a scrap.
        /// </summary>
        internal static float FloorScore(float belowEye, float area)
        {
            if (belowEye <= 0.9f || area < MinFloorArea) return 0f;
            float score = area * Mathf.Exp(2.2f * Mathf.Min(belowEye, 1.5f));
            return belowEye < 2.3f ? score : score * 0.02f; // nobody holds a phone so high: it is downstairs, or a picture in a shiny floor
        }

        /// <summary>
        /// A found surface as a wall: how far it reaches sideways and up, seen from the side the player is on. The
        /// phone gives a surface's size along the sides of the smallest rectangle round it, and that rectangle may
        /// stand on its end or lie aslant (ARKit since iOS 16, ARCore), so the outline itself is measured.
        /// </summary>
        internal static RoomWall Measure(Vector3 at, Quaternion turn, Vector3 viewer, NativeArray<Vector2> outline, Vector2 middle, Vector2 size)
        {
            Vector3 along = turn * Vector3.right, across = turn * Vector3.forward, n = turn * Vector3.up;
            if (Vector3.Dot(n, viewer - at) < 0f) n = -n;
            Vector3 right = Vector3.Cross(Vector3.up, n).normalized, up = Vector3.Cross(n, right);
            Vector2 sideways = new Vector2(Vector3.Dot(along, right), Vector3.Dot(across, right));
            Vector2 upwards = new Vector2(Vector3.Dot(along, up), Vector3.Dot(across, up));
            Vector2 low = Vector2.positiveInfinity, high = Vector2.negativeInfinity;
            bool drawn = outline.IsCreated && outline.Length >= 3;
            for (int i = 0; i < (drawn ? outline.Length : 4); i++)
            {
                Vector2 p = drawn ? outline[i] : middle + new Vector2((i & 1) == 0 ? -size.x : size.x, (i & 2) == 0 ? -size.y : size.y) * 0.5f;
                var q = new Vector2(Vector2.Dot(p, sideways), Vector2.Dot(p, upwards));
                low = Vector2.Min(low, q);
                high = Vector2.Max(high, q);
            }
            Vector2 mid = (low + high) * 0.5f, half = (high - low) * 0.5f;
            return new RoomWall { Center = at + right * mid.x + up * mid.y, Normal = n, Right = right, HalfWidth = half.x, HalfHeight = half.y };
        }

        /// <summary>
        /// Shows or hides the scan surfaces. Hidden planes are not drawn at all (before, a clear material
        /// kept every plane in the transparent pass, the floor across most of the screen). The collider
        /// and the visualizer's mesh updates stay, for shots and decals.
        /// </summary>
        private void SetPlanesVisible(bool visible)
        {
            if (_planes == null) return;
            _scanMaterial.color = visible ? new Color(0.95f, 0.95f, 0.92f, 0.35f) : Color.clear;
            foreach (var plane in _planes.trackables) Show(plane, visible);
        }

        private static void Show(ARPlane plane, bool visible)
        {
            if (plane.TryGetComponent(out MeshRenderer r)) r.forceRenderingOff = !visible;
        }

        /// <summary>
        /// Where there is no camera, a run does not begin where the last one ended, which may be with the nose at a wall. Before
        /// a page's camera the walls stand anew, one straight ahead.
        /// </summary>
        public void StandInTheMiddle()
        {
            if (_rig.Look != null && (_rig.OnPage || PhotoRoom.Picture != null)) _rig.Look.Home();
        }

        private void BuildVirtualRoom()
        {
            if (_planes != null)
            {
                _planes.enabled = false;
                _past.Clear();
                foreach (var plane in _planes.trackables) _past.Add(plane.trackableId);
            }
            var cam = _rig.WorldCamera.transform;
            bool own = _rig.OnPage;
            if (!own && PhotoRoom.Picture != null)
            {
                StandInTheMiddle();
                FloorY = cam.parent.position.y; // the look control counts its height from there
                HasFloor = true;
                if (_virtualRoom == null) _virtualRoom = PhotoRoom.Build(transform);
                PhotoRoom.Stand(_virtualRoom, FloorY);
                _virtualRoom.SetActive(true);
                _rig.MainLight.transform.rotation = PhotoRoom.Sun;
                Walls.Clear();
                PhotoRoom.AddWalls(Walls, FloorY);
                EndScan();
                return;
            }
            if (own) StandInTheMiddle();
            FloorY = cam.position.y - AssumedEyeHeight;
            HasFloor = true;
            GameObject room;
            if (own)
            {
                if (_unseenRoom == null) _unseenRoom = PlainRoom("UnseenRoom", null);
                room = _unseenRoom;
                _rig.Page.Show(true);
            }
            else
            {
                if (_virtualRoom == null)
                {
                    var mat = RuntimeMaterials.Lit("VirtualRoom", new Color(0.32f, 0.31f, 0.29f), 0f, 0.15f);
                    // Like the camera's picture: under everything, without depth, so a drone can break a hole in it.
                    mat.SetFloat("_ZWrite", 0f);
                    mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Background;
                    _virtualRoom = PlainRoom("VirtualRoom (editor)", mat);
                }
                room = _virtualRoom;
            }
            room.transform.position = new Vector3(0f, FloorY, 0f);
            room.SetActive(true);
            Walls.Clear();
            AddVirtualWall(new Vector3(0f, FloorY + 1.3f, 2.45f), Vector3.back);
            AddVirtualWall(new Vector3(0f, FloorY + 1.3f, -2.45f), Vector3.forward);
            AddVirtualWall(new Vector3(2.45f, FloorY + 1.3f, 0f), Vector3.left);
            AddVirtualWall(new Vector3(-2.45f, FloorY + 1.3f, 0f), Vector3.right);
            EndScan();
        }

        private void AddVirtualWall(Vector3 c, Vector3 n)
        {
            Walls.Add(new RoomWall { Center = c, Normal = n, Right = Vector3.Cross(Vector3.up, n), HalfWidth = 2.4f, HalfHeight = 1.3f });
        }

        /// <summary>A floor and four walls that stop shots, in this material or unseen.</summary>
        private GameObject PlainRoom(string name, Material mat)
        {
            var room = new GameObject(name);
            room.transform.SetParent(transform, false);
            MakeBox(room.transform, mat, new Vector3(0f, -0.05f, 0f), new Vector3(5f, 0.1f, 5f));
            MakeBox(room.transform, mat, new Vector3(0f, 1.3f, 2.5f), new Vector3(5f, 2.6f, 0.1f));
            MakeBox(room.transform, mat, new Vector3(0f, 1.3f, -2.5f), new Vector3(5f, 2.6f, 0.1f));
            MakeBox(room.transform, mat, new Vector3(2.5f, 1.3f, 0f), new Vector3(0.1f, 2.6f, 5f));
            MakeBox(room.transform, mat, new Vector3(-2.5f, 1.3f, 0f), new Vector3(0.1f, 2.6f, 5f));
            return room;
        }

        private static void MakeBox(Transform parent, Material mat, Vector3 pos, Vector3 size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "VirtualSurface";
            go.layer = Layers.Room;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = size;
            var drawn = go.GetComponent<Renderer>();
            if (mat != null) drawn.sharedMaterial = mat;
            else drawn.enabled = false;
        }
    }

    /// <summary>1 m grid (plane UVs are in metres) over a faint fill, generated once (scan surfaces).</summary>
    internal static class ScanGridTexture
    {
        private static Texture2D _tex;

        public static Texture2D Get()
        {
            if (_tex != null) return _tex;
            const int n = 64;
            _tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { name = "ScanGrid", wrapMode = TextureWrapMode.Repeat };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                bool line = x < 2 || y < 2;
                byte a = line ? (byte)200 : (byte)28;
                px[y * n + x] = new Color32(255, 255, 255, a);
            }
            _tex.SetPixels32(px);
            _tex.Apply(true, true);
            return _tex;
        }
    }
}
