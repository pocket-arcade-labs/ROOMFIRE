#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using Roomfire.CameraRig;
using Roomfire.Core;
using Roomfire.Enemies;
using Roomfire.Multiplayer;
using Roomfire.UI.V2;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.XR;
using UnityEngine.TestTools;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using UnityEngine.XR.Management;
using UnityEngine.XR.Simulation;
using Object = UnityEngine.Object;

namespace Roomfire.Tests.Art
{
    /// <summary>
    /// The game with AR, in the room that AR Foundation simulates for the editor: a phone is moved about in it, its walls and
    /// floor are found bit by bit as on a phone, its camera shows the room behind the weapon, and it sees the sync code on a
    /// friend's screen. How well a real phone's sensors do that is not tested here; what the game makes of it is.
    /// </summary>
    [PrebuildSetup(typeof(WeaponSnapshotTests))]
    public sealed class SimulatedRoomTests : PlayedGame
    {
        /// <summary>The room inside its walls, which stand along the axes; the floor's middle is the zero point.</summary>
        private static readonly Vector3 Size = new Vector3(5f, 2.6f, 4f);
        /// <summary>A table in it. Its top is no floor, however large; its sides are found as a cupboard's would be.</summary>
        private static readonly Bounds Table = new Bounds(new Vector3(-1.45f, 0.375f, 1.2f), new Vector3(1.3f, 0.75f, 0.7f));
        private const string CodeAsset = "Assets/SimulatedSyncCode.asset";
        /// <summary>
        /// The room behind the game, and nothing else. The package's own backdrop also writes how far the room is, and does it
        /// for the other half of the graphics interfaces: on this one it would stand before everything the game draws.
        /// </summary>
        private const string Backdrop = @"Shader ""Hidden/SimulatedRoom""
{
    Properties { _TextureSingle (""Room"", 2D) = ""black"" {} }
    SubShader
    {
        Tags { ""Queue"" = ""Background"" }
        Pass
        {
            Cull Off ZTest Always ZWrite Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include ""UnityCG.cginc""
            sampler2D _TextureSingle;
            struct v2f { float4 at : SV_POSITION; float2 uv : TEXCOORD0; };
            v2f vert(appdata_img v) { v2f o; o.at = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord; return o; }
            fixed4 frag(v2f i) : SV_Target { return tex2D(_TextureSingle, i.uv); }
            ENDCG
        }
    }
}";
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Assembly Package = typeof(SimulationLoader).Assembly;

        private readonly List<Action> _back = new List<Action>();
        private readonly HashSet<Vector3> _holes = new HashSet<Vector3>();
        private GameObject _model;
        private Transform _phone;
        private HandheldARInputDevice _sense;
        private XRGeneralSettings _xr, _wasXr;
        private float _turned;

        // The simulated camera takes its size from the game's camera, and the room is to be seen in the pictures.
        protected override int Coarse => 2;

        // ------------------------------------------------------------------ the simulated phone and room

        protected override IEnumerator Before()
        {
            _model = Room();
            _phone = null;
            _turned = 0f;
            _holes.Clear();
            Set(Settings("XRSimulationPreferences"), "m_EnvironmentPrefab", _model);
            // A phone finds a wall in seconds, a slow machine here with a hundredth of the pictures: each look finds more.
            object look = Activator.CreateInstance(Inner("EnvironmentScanParams"));
            Set(look, "m_RaysPerCast", 1000);
            Set(look, "m_MinimumRescanTime", 0.02f);
            Set(Settings("XRSimulationRuntimeSettings"), "m_EnvironmentScanParams", look);

            // The package does this itself only in a project that has its loader switched on for the editor.
            InputSystem.RegisterLayout<HandheldARInputDevice>(matches: new InputDeviceMatcher()
                .WithInterface(XRUtilities.InterfaceMatchAnyVersion).WithProduct("(XR Simulation)"));
            _wasXr = XRGeneralSettings.Instance;
            _xr = ScriptableObject.CreateInstance<XRGeneralSettings>();
            _xr.Manager = ScriptableObject.CreateInstance<XRManagerSettings>();
#pragma warning disable CS0618
            _xr.Manager.loaders = new List<XRLoader> { ScriptableObject.CreateInstance<SimulationLoader>() };
#pragma warning restore CS0618
            XRGeneralSettings.Instance = _xr;
            _xr.Manager.InitializeLoaderSync();
            Assert.IsNotNull(_xr.Manager.activeLoader, "the simulation does not start");
            yield return null;
        }

        protected override void Ending()
        {
            // Before the game lets go of its list of pictures, which would destroy the code in it.
            if (!string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(CodeAsset, AssetPathToGUIDOptions.OnlyExistingAssets))) AssetDatabase.DeleteAsset(CodeAsset);
        }

        protected override IEnumerator After()
        {
            if (_sense != null) InputSystem.RemoveDevice(_sense);
            _sense = null;
            if (_xr != null)
            {
                if (_xr.Manager.activeLoader != null) _xr.Manager.DeinitializeLoader();
                XRGeneralSettings.Instance = _wasXr;
                foreach (var loader in _xr.Manager.activeLoaders) Object.Destroy(loader);
                Object.Destroy(_xr.Manager);
                Object.Destroy(_xr);
                _xr = null;
            }
            for (int i = _back.Count - 1; i >= 0; i--) _back[i]();
            _back.Clear();
            if (_model != null) Object.Destroy(_model);
            _model = null;
            for (int i = 0; i < 3; i++) yield return null; // the room's scene closes
        }

        protected override string Findings()
        {
            var say = new StringBuilder("\n[room] AR ").Append(ARSession.state).Append(", the phone at ").Append(_phone == null ? "none" : _phone.position + " " + _phone.eulerAngles)
                .Append(", the camera at ").Append(Eye.position).Append(' ').Append(Eye.eulerAngles).Append(", devices");
            foreach (var d in InputSystem.devices) say.Append(' ').Append(d.layout);
            if (_sense != null) say.Append(", its last word ").Append(_sense.devicePosition.ReadValue()).Append(" at ").Append(_sense.lastUpdateTime.ToString("0.0")).Append(" of ").Append(Time.realtimeSinceStartup.ToString("0.0")).Append(" s");
            var scan = _root.Scanner;
            say.Append("; floor ").Append(scan.HasFloor ? InRoom(new Vector3(0f, scan.FloorY, 0f)).y.ToString("0.000") : "none").Append(", walls ").Append(scan.Walls.Count);
            foreach (var w in scan.Walls) say.Append("; ").Append(Told(w));
            return say.ToString();
        }

        private static Type Inner(string name) => Package.GetType("UnityEngine.XR.Simulation." + name, true);

        private static object Settings(string name) => ScriptableSettingsBase.GetInstanceByType(Inner(name));

        /// <summary>Sets what the package keeps to itself, until the test is over.</summary>
        private void Set(object of, string name, object value)
        {
            var field = of.GetType().GetField(name, Any);
            Assert.IsNotNull(field, of.GetType().Name + " has no " + name + " any more");
            object was = field.GetValue(of);
            _back.Add(() => field.SetValue(of, was));
            field.SetValue(of, value);
        }

        /// <summary>
        /// The room is switched off, and stands in the game's own space until the AR session starts and copies it into one of its
        /// own (<see cref="Taken"/>).
        /// </summary>
        private GameObject Room()
        {
            var room = new GameObject("SimulatedRoom");
            room.SetActive(false);
            var rules = room.AddComponent(Inner("SimulationEnvironment"));
            Set(rules, "m_CameraStartingPose", new Pose(new Vector3(0f, Eyes, 0f), Quaternion.identity));
            Set(rules, "m_CameraMovementBounds", new Bounds(new Vector3(0f, 1.3f, 0f), new Vector3(Size.x - 0.3f, 2.4f, Size.z - 0.3f)));
            Material boards = RuntimeMaterials.Lit("Boards", new Color(0.42f, 0.31f, 0.22f), 0f, 0.35f), plaster = RuntimeMaterials.Lit("Plaster", new Color(0.72f, 0.71f, 0.67f), 0f, 0.1f),
                     blue = RuntimeMaterials.Lit("Blue", new Color(0.36f, 0.45f, 0.52f), 0f, 0.1f), oak = RuntimeMaterials.Lit("Oak", new Color(0.3f, 0.2f, 0.13f), 0f, 0.4f);
            const float thick = 0.1f;
            Vector3 half = Size * 0.5f;
            Box(room, boards, new Vector3(0f, -thick * 0.5f, 0f), new Vector3(Size.x + 2f * thick, thick, Size.z + 2f * thick));
            Box(room, plaster, new Vector3(0f, half.y, half.z + thick * 0.5f), new Vector3(Size.x + 2f * thick, Size.y, thick));
            Box(room, plaster, new Vector3(0f, half.y, -half.z - thick * 0.5f), new Vector3(Size.x + 2f * thick, Size.y, thick));
            Box(room, blue, new Vector3(half.x + thick * 0.5f, half.y, 0f), new Vector3(thick, Size.y, Size.z));
            Box(room, blue, new Vector3(-half.x - thick * 0.5f, half.y, 0f), new Vector3(thick, Size.y, Size.z));
            const float top = 0.04f, leg = 0.05f;
            Vector3 table = Table.center, to = Table.extents - new Vector3(leg, 0f, leg) * 0.5f;
            Box(room, oak, new Vector3(table.x, Table.max.y - top * 0.5f, table.z), new Vector3(Table.size.x, top, Table.size.z));
            for (int i = 0; i < 4; i++)
                Box(room, oak, table + new Vector3((i & 1) == 0 ? -to.x : to.x, -top * 0.5f, (i & 2) == 0 ? -to.z : to.z), new Vector3(leg, Table.size.y - top, leg));
            var lamp = new GameObject("Lamp").AddComponent<Light>();
            lamp.transform.SetParent(room.transform, false);
            lamp.transform.localPosition = new Vector3(0f, 2.2f, 0f);
            lamp.type = LightType.Point;
            lamp.range = 9f;
            lamp.intensity = 3f;
            return room;
        }

        private static void Box(GameObject room, Material look, Vector3 at, Vector3 size)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.transform.SetParent(room.transform, false);
            box.transform.localPosition = at;
            box.transform.localScale = size;
            box.GetComponent<MeshRenderer>().sharedMaterial = look;
        }

        /// <summary>The AR session has started and taken the room.</summary>
        private IEnumerator Taken()
        {
            yield return Until(() => ARSession.state == ARSessionState.SessionTracking, 20f, "the AR session does not start");
            Object.Destroy(_model);
            var phone = Object.FindAnyObjectByType<SimulationCameraPoseProvider>();
            Assert.IsNotNull(phone, "there is no simulated phone");
            _phone = phone.transform;
            _root.gameObject.AddComponent<BeforePictures>();
            var shader = ShaderUtil.CreateShaderAsset(Backdrop);
            var backdrop = new Material(shader);
            _back.Add(() => { Object.Destroy(backdrop); Object.Destroy(shader); });
            var behind = _root.Rig.WorldCamera.GetComponent<ARCameraBackground>();
            behind.customMaterial = backdrop;
            behind.useCustomMaterial = true;
            // The engine passes on where a phone is only if the new input was on when it started. It was not on a build machine
            // that makes the project's settings on the spot, so there the phone says it itself (Carry).
            if (InputSystem.GetDevice<HandheldARInputDevice>() == null) _sense = InputSystem.AddDevice<HandheldARInputDevice>();
        }

        /// <summary>
        /// Before each picture the engine tells the parts that must stand right in it, and AR's planes are put where the camera's
        /// room is. Without a window there are no pictures but the test's own, and nobody is told.
        /// </summary>
        private sealed class BeforePictures : MonoBehaviour
        {
            private static readonly MethodInfo Tell = typeof(Application).GetMethod("InvokeOnBeforeRender", BindingFlags.Static | BindingFlags.NonPublic);
            private void LateUpdate() => Tell.Invoke(null, null);
        }

        /// <summary>A place of the game as seen in the room.</summary>
        private Vector3 InRoom(Vector3 world) => _root.Rig.Origin.TrackablesParent.InverseTransformPoint(world);

        // ------------------------------------------------------------------ who holds the phone

        /// <summary>One frame of somebody who turns round where they stand, as the scan asks for.</summary>
        private void Turn()
        {
            _turned += Mathf.Min(120f * Time.deltaTime, 6f);
            Point(Quaternion.Euler(10f, _turned, 0f));
        }

        private void Point(Quaternion way) => Carry(new Vector3(0f, Eyes, 0f) + way * new Vector3(0f, 0f, 0.3f), way);

        private void LookAt(Vector3 world) => Carry(_phone.position, Quaternion.LookRotation(world - Eye.position));

        private void Carry(Vector3 at, Quaternion way)
        {
            _phone.SetPositionAndRotation(at, way);
            if (_sense == null) return;
            using (StateEvent.From(_sense, out var says))
            {
                _sense.devicePosition.WriteValueIntoEvent(at, says);
                _sense.deviceRotation.WriteValueIntoEvent(way, says);
                InputSystem.QueueEvent(says);
            }
        }

        // ------------------------------------------------------------------ what has to be right

        private string Told(RoomWall w)
        {
            Vector3 at = InRoom(w.Center);
            return "a wall at " + at.ToString("0.00") + " facing " + w.Normal.ToString("0.00") + ", " + (w.HalfWidth * 2f).ToString("0.00") + " x " + (w.HalfHeight * 2f).ToString("0.00") + " m";
        }

        /// <summary>
        /// It lies on one of the four walls, or on a side of the table: neither before nor behind it, and nowhere further than it
        /// reaches. True for a wall.
        /// </summary>
        private bool OnWall(string what, Vector3 at, Vector3 faces, Rect round, float over)
        {
            at = InRoom(at);
            int axis = Mathf.Abs(faces.x) > Mathf.Abs(faces.z) ? 0 : 2, along = 2 - axis;
            float way = Mathf.Sign(faces[axis]);
            var inward = Vector3.zero;
            inward[axis] = way;
            Assert.Less(Vector3.Angle(faces, inward), 3f, what + " is aslant");
            var walls = new Bounds(new Vector3(0f, Size.y * 0.5f, 0f), Size);
            bool wall = Mathf.Abs(at[axis] - (walls.center[axis] - way * walls.extents[axis])) < 0.06f;
            if (!wall) Assert.AreEqual(Table.center[axis] + way * Table.extents[axis], at[axis], 0.06f, what + " is neither on a wall nor on the table");
            var on = wall ? walls : Table;
            Assert.LessOrEqual(Mathf.Abs(at[along] - on.center[along]) + round.width * 0.5f, on.extents[along] + over, what + " is wider than what it is on");
            Assert.GreaterOrEqual(at.y + round.yMin, -over, what + " goes through the floor");
            Assert.LessOrEqual(at.y + round.yMax, on.max.y + over, what + " is higher than what it is on");
            return wall;
        }

        private void HolesOnWalls()
        {
            foreach (var hole in _root.Pve.GetComponentsInChildren<WallBreach>())
                if (!hole.IsIdle && hole.Size != BreachSize.Floor && _holes.Add(hole.transform.position)) OnWall(hole.Size, hole.transform.position, hole.transform.forward);
        }

        private bool OnWall(BreachSize hole, Vector3 at, Vector3 faces) => OnWall("the breach " + hole + " at " + InRoom(at).ToString("0.00"), at, faces, WallBreach.Frame(hole), 0.3f);

        // STUDY: once, to see why neither the found surfaces nor the holes are in the pictures.
        private void Study(string name, Transform hole)
        {
            var eye = _root.Rig.WorldCamera;
            var sim = _phone.GetComponent<Camera>();
            var behind = eye.GetComponent<ARCameraBackground>();
            var say = new StringBuilder("[study] ").Append(name).Append(" on ").Append(SystemInfo.graphicsDeviceType).Append(", reversed depth ").Append(SystemInfo.usesReversedZBuffer)
                .Append(", backdrop ").Append(behind.material == null ? "none" : behind.material.shader.name + " supported " + behind.material.shader.isSupported).Append(", drawn ").Append(behind.backgroundRenderingEnabled).Append(' ').Append(behind.currentRenderingMode)
                .Append(", picture size ").Append(_root.Rig.Load != null ? ScalableBufferManager.widthScaleFactor : 0f);
            foreach (var c in new[] { eye, sim })
            {
                Matrix4x4 at = c.cameraToWorldMatrix, lens = c.projectionMatrix;
                say.Append("\n[study] ").Append(c.name).Append(" at ").Append(c.transform.position.ToString("0.000")).Append(' ').Append(c.transform.eulerAngles.ToString("0.0"))
                   .Append(", draws from ").Append(((Vector3)at.GetColumn(3)).ToString("0.000")).Append(" towards ").Append((-(Vector3)at.GetColumn(2)).ToString("0.000"))
                   .Append(", lens ").Append(c.fieldOfView.ToString("0.00")).Append(" / ").Append(lens.m00.ToString("0.000")).Append(' ').Append(lens.m11.ToString("0.000")).Append(' ').Append(lens.m02.ToString("0.000")).Append(' ').Append(lens.m12.ToString("0.000"))
                   .Append(", ").Append(c.targetTexture == null ? "no picture" : c.targetTexture.width + " x " + c.targetTexture.height).Append(", clears ").Append(c.clearFlags).Append(", sees ").Append(c.cullingMask.ToString("X8"));
            }
            var space = _root.Rig.Origin.TrackablesParent;
            say.Append("\n[study] found things stand at ").Append(space.position.ToString("0.000")).Append(' ').Append(space.eulerAngles.ToString("0.0"));
            foreach (var plane in space.GetComponentsInChildren<ARPlane>(true))
            {
                var r = plane.GetComponent<MeshRenderer>();
                var mesh = plane.GetComponent<MeshFilter>().sharedMesh;
                say.Append("\n[study] surface ").Append(plane.alignment).Append(' ').Append(plane.trackingState).Append(" at ").Append(plane.transform.localPosition.ToString("0.00")).Append(" up ").Append(plane.transform.up.ToString("0.0"))
                   .Append(", in the picture at ").Append(eye.WorldToViewportPoint(plane.transform.position).ToString("0.00")).Append(", ").Append(mesh == null ? -1 : mesh.vertexCount).Append(" points, layer ").Append(plane.gameObject.layer)
                   .Append(", on ").Append(r.enabled).Append(", off by force ").Append(r.forceRenderingOff).Append(", seen ").Append(r.isVisible).Append(", bounds ").Append(r.bounds.size.ToString("0.00"))
                   .Append(", ").Append(r.sharedMaterial.shader.name).Append(' ').Append(r.sharedMaterial.color).Append(' ').Append(r.sharedMaterial.renderQueue);
            }
            if (hole != null)
            {
                say.Append("\n[study] the hole at ").Append(InRoom(hole.position).ToString("0.000")).Append(", in the game's picture at ").Append(eye.WorldToViewportPoint(hole.position).ToString("0.000"))
                   .Append(", in the room's at ").Append(sim.WorldToViewportPoint(InRoom(hole.position)).ToString("0.000"));
                foreach (var r in hole.GetComponentsInChildren<MeshRenderer>(true))
                    say.Append("\n[study] ").Append(r.name).Append(" there ").Append(r.gameObject.activeInHierarchy).Append(" on ").Append(r.enabled).Append(" seen ").Append(r.isVisible).Append(' ').Append(r.sharedMaterial == null ? "nothing" : r.sharedMaterial.shader.name + " " + r.sharedMaterial.renderQueue).Append(' ').Append(r.bounds.size.ToString("0.00"));
                foreach (var e in _root.Pve.GetComponentsInChildren<Enemy>()) say.Append("\n[study] drone ").Append(InRoom(e.transform.position).ToString("0.00")).Append(" alive ").Append(e.IsAlive).Append(", in the picture at ").Append(eye.WorldToViewportPoint(e.transform.position).ToString("0.00"));
            }
            var sun = _root.Rig.MainLight;
            say.Append("\n[study] light ").Append(sun.intensity.ToString("0.00")).Append(' ').Append(sun.color).Append(" towards ").Append(sun.transform.forward.ToString("0.00")).Append(", round about ").Append(RenderSettings.ambientMode).Append(' ')
               .Append(RenderSettings.ambientSkyColor).Append(' ').Append(RenderSettings.ambientEquatorColor).Append(' ').Append(RenderSettings.ambientGroundColor).Append(' ').Append(RenderSettings.ambientIntensity.ToString("0.00"))
               .Append(", probe ").Append(RenderSettings.ambientProbe[0, 0].ToString("0.000")).Append(", mirrors ").Append(RenderSettings.reflectionIntensity.ToString("0.00"));
            Debug.Log(say.ToString());
            Picture(name + ".png");
            var room = Read(sim.targetTexture, TextureFormat.RGBA32, false);
            Roomfire.Tests.UiV2.UiV2SnapshotTests.Print(name + "_room.png", room.EncodeToPNG());
            Object.Destroy(room);
            behind.enabled = false;
            var alone = See();
            Roomfire.Tests.UiV2.UiV2SnapshotTests.Print(name + "_game.png", alone.EncodeToPNG());
            Object.Destroy(alone);
            behind.enabled = true;
        }

        // ------------------------------------------------------------------ the game

        [UnityTest, Timeout(600000)]
        public IEnumerator DefendTheRoom()
        {
            yield return Accept(false);
            Assert.IsTrue(_root.Rig.IsAr, "the game has not seen that there is AR");
            _model.SetActive(true);
            yield return Press(Labelled("home.pve"), "DEFEND THE ROOM");
            yield return Taken();
            var scan = _root.Scanner;
            Assert.IsTrue(scan.IsScanning, "the room is not scanned");

            // The phone is held at the wall ahead until there is a floor, then turned.
            for (float t = 0f; scan.IsScanning && !scan.HasFloor; t += Time.deltaTime)
            {
                if (t > 12f) Fail("no floor is found");
                Point(Quaternion.Euler(14f, 12f * Mathf.Sin(4f * t), 0f));
                yield return null;
            }
            Assert.Less(Vector3.Distance(InRoom(Eye.position), _phone.position), 0.1f, "the game's camera is not where the phone is" + Findings());
            for (float t = 0f; t < 0.8f; t += Time.deltaTime) // what is found is drawn a moment later
            {
                Point(Quaternion.Euler(14f, 4f * Mathf.Sin(4f * t), 0f));
                yield return null;
            }
            if (scan.IsScanning) Study("room_scan", null);
            while (scan.IsScanning)
            {
                Turn();
                yield return null;
            }
            Assert.IsTrue(scan.HasFloor, "the scan ended without a floor");
            Assert.GreaterOrEqual(scan.Walls.Count, RoomScanner.WallsWanted, "the scan ended without its walls");
            Assert.Greater(scan.ScanTimeLeft, 0f, "the scan only ended because its time was up");
            yield return Until(() => _root.Pve.IsPlaying, 10f, "the run does not start");
            while (_turned < 400f)
            {
                Turn();
                HolesOnWalls();
                yield return null;
            }
            yield return Wait(0.5f); // the game looks at what was found four times a second

            Debug.Log(Findings());
            Assert.AreEqual(0f, InRoom(new Vector3(0f, scan.FloorY, 0f)).y, 0.03f, "the floor is not where it is");
            int real = 0;
            foreach (var wall in scan.Walls)
                if (OnWall(Told(wall), wall.Center, wall.Normal, new Rect(-wall.HalfWidth, -wall.HalfHeight, wall.HalfWidth * 2f, wall.HalfHeight * 2f), 0.15f)) real++;
            Assert.GreaterOrEqual(real, 3, "walls that were looked at are missing");

            // They come out of the walls that were found.
            yield return InPlay();
            WallBreach opens = null;
            for (double end = Time.realtimeSinceStartupAsDouble + 60.0; opens == null; )
            {
                if (Time.realtimeSinceStartupAsDouble > end) Fail("no drone breaks through a wall");
                foreach (var hole in _root.Pve.GetComponentsInChildren<WallBreach>()) if (!hole.IsIdle && hole.Size != BreachSize.Floor) opens = hole;
                HolesOnWalls();
                yield return null;
            }
            for (float t = 0f; t < 0.6f; t += Time.deltaTime)
            {
                Debug.Log("[study] looking at " + InRoom(opens.transform.position).ToString("0.000") + " from " + _phone.position.ToString("0.000") + " " + _phone.eulerAngles.ToString("0.0")
                    + ", the camera " + InRoom(Eye.position).ToString("0.000") + " " + Eye.eulerAngles.ToString("0.0") + ", a frame of " + Time.deltaTime.ToString("0.000") + " s");
                LookAt(opens.transform.position);
                HolesOnWalls();
                yield return null;
            }
            Study("room_breach", opens.transform);
            // The big one's hole is taller than the table: it does not open there even while the player looks at it.
            for (float t = 0f; t < 0.4f; t += Time.deltaTime)
            {
                LookAt(_root.Rig.Origin.TrackablesParent.TransformPoint(Table.center));
                HolesOnWalls();
                yield return null;
            }
            for (int i = 0; i < 40; i++)
                if (_root.Pve.Place(_root.Pve.DefinitionFor(EnemyKind.Breacher), out var at, out var way) != BreachSize.Floor)
                    Assert.IsTrue(OnWall(BreachSize.Breacher, at, way * Vector3.forward), "the big hole is in the table");

            // And they are hit where the phone points.
            yield return Until(() => !_root.Rehearsal.Running, 30f, "the rehearsal does not end");
            Hold(true);
            Enemy target = null;
            for (double end = Time.realtimeSinceStartupAsDouble + 60.0; target == null || target.IsAlive; )
            {
                if (Time.realtimeSinceStartupAsDouble > end) Fail("no drone falls");
                if (target == null) target = Nearest();
                if (target != null) LookAt(target.transform.position);
                HolesOnWalls();
                yield return null;
            }
            Hold(false);
            Debug.Log("[room] " + _holes.Count + " breaches, all of them on the walls");
            yield return LeaveByMenu();
            yield return At(RfMenu.Home);
            NoFaults();
        }

        /// <summary>
        /// The host's phone makes its screen the shared origin and is then turned towards a friend, whose phone reads the code
        /// on it. Both have to say the same of every place in the room.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator TheSyncCode()
        {
            yield return Accept(false);
            var rig = _root.Rig;
            rig.Origin.CameraYOffset = 0f; // the simulation tells what is in sight by the game's camera, and does not know of this
            var code = _root.GetComponentInChildren<OriginMarker>(true);
            Assert.IsNotNull(code, "nothing in the game reads the code");
            var places = new[] { new Vector3(-2f, 0f, 1.5f), new Vector3(2f, 1.2f, -1.5f), new Vector3(0f, 2f, 0f) };

            var host = new GameObject("HostPhone").transform;
            var fromLens = new Vector2(-0.065f, -0.02f);
            SharedOrigin.Reset();
            code.Forget();
            host.SetPositionAndRotation(new Vector3(0.9f, 1.3f, 0.7f), Quaternion.Euler(24f, 205f, 3f));
            Assert.IsTrue(code.AnchorAsHostScreen(host, fromLens));
            host.SetPositionAndRotation(new Vector3(0.6f, 1.15f, 0.8f), Quaternion.Euler(26f, 25f, -4f));
            Assert.IsTrue(code.AnchorAsHostScreen(host, fromLens), "a phone that is turned round does not say so");
            Vector3 at = code.MarkerSharedPosition, lean = code.MarkerLean;
            float yaw = code.MarkerSharedYaw;
            var hostSays = Array.ConvertAll(places, SharedOrigin.ToShared);

            // The screen with the code on it, in the friend's room: x to the right, y out of the glass, z up.
            AssetDatabase.CreateAsset(OriginMarker.Texture, CodeAsset);
            var screen = new GameObject("HostScreen");
            screen.transform.SetParent(_model.transform, false);
            Vector3 middle = host.position + host.right * fromLens.x + host.up * fromLens.y, outward = -host.forward;
            screen.transform.SetPositionAndRotation(middle, Quaternion.LookRotation(host.up, outward));
            var picture = screen.AddComponent<SimulatedTrackedImage>();
            Set(picture, "m_Image", OriginMarker.Texture);
            Set(picture, "m_ImagePhysicalSizeMeters", Vector2.one * OriginMarker.ScreenWidthMeters);
            Set(picture, "m_QuadMesh", null);
            Object.Destroy(host.gameObject);

            SharedOrigin.Reset();
            code.Forget();
            _model.SetActive(true);
            rig.StartSession();
            yield return Taken();
            bool found = false;
            Action find = () => found = true;
            code.Anchored += find;
            code.MarkerAt(at, yaw, lean, false, 1);
            code.BeginScan();
            float began = Time.realtimeSinceStartup;
            yield return Until(() =>
            {
                // Half a metre off and a little to the side, in a hand that is not quite still.
                var from = middle + Quaternion.Euler(0f, 14f + 2f * Mathf.Sin(3f * Time.time), 0f) * outward * 0.5f;
                Carry(from, Quaternion.LookRotation(middle - from));
                return found;
            }, 30f, "the code is not read");
            code.Anchored -= find;
            Assert.IsFalse(code.IsScanning, "the scan goes on after the code was read");
            Assert.IsFalse(code.Outdated);
            float off = 0f;
            for (int i = 0; i < places.Length; i++) off = Mathf.Max(off, Vector3.Distance(hostSays[i], SharedOrigin.ToShared(places[i])));
            Debug.Log("[room] the code was read in " + (Time.realtimeSinceStartup - began).ToString("0.0") + " s; the two phones are " + (off * 100f).ToString("0.0") + " cm apart at the walls");
            Assert.Less(off, 0.02f, "the two phones do not share one origin");
            NoFaults();
        }
    }
}
#endif
