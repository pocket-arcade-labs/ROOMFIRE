#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using Roomfire.CameraRig;
using Roomfire.Core;
using Roomfire.Enemies;
using Roomfire.Multiplayer;
using Roomfire.UI;
using Roomfire.UI.V2;
using Roomfire.Weapons;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.XR;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using UnityEngine.XR.Management;
using UnityEngine.XR.Simulation;
using Object = UnityEngine.Object;
using TouchPhase = UnityEngine.TouchPhase;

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

        private const int RoomLayer = 24;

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
            var rules = Settings("XRSimulationRuntimeSettings");
            Set(rules, "m_EnvironmentScanParams", look);
            // The layer it takes for the room by itself is that of the weapon in the hands: the room would be drawn once more
            // over everything that stands in it, and its lamp would shine on the weapon.
            Set(rules, "m_EnvironmentLayer", RoomLayer);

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

        private IEnumerator Walk(Vector3 to, Vector3 towards)
        {
            Vector3 from = _phone.position;
            float seconds = Vector3.Distance(from, to) / 1.2f;
            for (float t = 0f; t < seconds; t += Time.deltaTime)
            {
                var at = Vector3.Lerp(from, to, t / seconds);
                Carry(at, Quaternion.LookRotation(towards - at));
                yield return null;
            }
            Carry(to, Quaternion.LookRotation(towards - to));
        }

        /// <summary>The camera stays on a spot until the screen has nothing against a base there, or says <paramref name="blocked"/>.</summary>
        private IEnumerator Aim(Vector3 spot, string blocked, string otherwise)
        {
            string says = blocked == null ? null : RfStrings.Get(blocked);
            for (float t = 0f; t < 0.4f; t += Time.deltaTime)
            {
                LookAt(spot);
                yield return null;
            }
            yield return Until(() => { LookAt(spot); return Menu.State.BaseBlocked == says; }, 20f, otherwise);
        }

        /// <summary>One frame of somebody who holds the phone before a friend's screen, a little to the side and not quite still.</summary>
        private void Scan(Pose glass, float away)
        {
            var from = glass.position + Quaternion.Euler(0f, 14f + 2f * Mathf.Sin(3f * Time.time), 0f) * -glass.forward * away;
            Carry(from, Quaternion.LookRotation(glass.position - from));
        }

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

        // ------------------------------------------------------------------ a friend's phone in the room

        /// <summary>The middle of its screen, x to the right, y out of the glass, z up. <paramref name="glass"/> is turned as the phone is, away from who holds it.</summary>
        private GameObject Glass(string name, Pose glass)
        {
            var screen = new GameObject(name);
            screen.transform.SetParent(_model.transform, false);
            screen.transform.SetPositionAndRotation(glass.position, Quaternion.LookRotation(glass.up, -glass.forward));
            return screen;
        }

        private void ShowSyncCode(Pose glass)
        {
            AssetDatabase.CreateAsset(OriginMarker.Texture, CodeAsset);
            var picture = Glass("SyncCode", glass).AddComponent<SimulatedTrackedImage>();
            Set(picture, "m_Image", OriginMarker.Texture);
            Set(picture, "m_ImagePhysicalSizeMeters", Vector2.one * OriginMarker.ScreenWidthMeters);
            Set(picture, "m_QuadMesh", null);
        }

        /// <summary>The large join code, on the white page the game shows it on.</summary>
        private void ShowJoinCode(Pose glass, JoinInfo room)
        {
            const int page = 4, modules = 21;
            const float side = 0.055f;
            var code = QrCodec.Encode(room.ToString(), page);
            Assert.AreEqual(modules + 2 * page, code.width / 12, "the join code has grown");
            var look = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { mainTexture = code };
            _back.Add(() => { Object.Destroy(look); Object.Destroy(code); });
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad); // seen from behind its z
            quad.transform.SetParent(Glass("JoinCode", glass).transform, false);
            quad.transform.localRotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
            quad.transform.localScale = Vector3.one * (side * (modules + 2 * page) / modules);
            quad.GetComponent<MeshRenderer>().sharedMaterial = look;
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

        /// <summary>While the player looks about: the holes are in walls, and nobody is shot down for not shooting, however long it takes.</summary>
        private void Meanwhile()
        {
            HolesOnWalls();
            RunRules.Health = PveHealth.Full;
        }

        private bool OnWall(BreachSize hole, Vector3 at, Vector3 faces) => OnWall("the breach " + hole + " at " + InRoom(at).ToString("0.00"), at, faces, WallBreach.Frame(hole), 0.3f);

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
            Assert.AreEqual(RoomWords.Of(ScanStep.Floor), Text("pve-scan-text"), "what the screen asks for first");

            // The phone is held as the screen asks: at the floor until that is found, at two walls, and then it is turned.
            for (float t = 0f; scan.IsScanning && !scan.HasFloor; t += Time.deltaTime)
            {
                if (t > 12f) Fail("no floor is found");
                Point(Quaternion.Euler(60f, 35f + 12f * Mathf.Sin(4f * t), 0f));
                yield return null;
            }
            Assert.IsTrue(scan.IsScanning, "the scan ended before a wall was looked at");
            Assert.Less(Vector3.Distance(InRoom(Eye.position), _phone.position), 0.1f, "the game's camera is not where the phone is" + Findings());
            // Both walls may be found at one look, and then the scan is over: for the picture they are counted a moment later.
            scan.enabled = false;
            for (float t = 0f; t < 1f; t += Time.deltaTime)
            {
                Point(Quaternion.Euler(25f, 35f + 4f * Mathf.Sin(4f * t), 0f));
                yield return null;
            }
            Assert.AreEqual(RoomWords.Of(ScanStep.Walls), Text("pve-scan-text"), "what the screen asks for once there is a floor");
            Assert.IsTrue(Named("pve-scan-start").enabledSelf, "START NOW is off on a phone that knows where it is");
            Picture("room_scan.png");
            scan.enabled = true;
            while (scan.IsScanning)
            {
                Turn();
                yield return null;
            }
            Assert.IsTrue(scan.HasFloor, "the scan ended without a floor");
            Assert.GreaterOrEqual(scan.Walls.Count, RoomScan.WallsWanted, "the scan ended without its walls");
            Assert.Greater(scan.ScanTimeLeft, 0f, "the scan only ended because its time was up");
            yield return Until(() => _root.Pve.IsPlaying, 10f, "the run does not start");
            yield return InPlay();
            yield return Until(() => !_root.Rehearsal.Running, 30f, "the rehearsal does not end");
            yield return ShotsAtTheBlueWall();

            // A drone comes out of a wall that was found.
            WallBreach opens = null;
            for (double end = Time.realtimeSinceStartupAsDouble + 60.0; opens == null || opens.IsOpening; )
            {
                if (Time.realtimeSinceStartupAsDouble > end) Fail("no drone breaks through a wall");
                foreach (var hole in _root.Pve.GetComponentsInChildren<WallBreach>()) if (opens == null && hole.IsOpening && hole.Size != BreachSize.Floor) opens = hole;
                if (opens != null) LookAt(opens.transform.position);
                Meanwhile();
                yield return null;
            }
            for (float t = 0f; t < 0.9f; t += Time.deltaTime)
            {
                LookAt(opens.transform.position);
                Meanwhile();
                yield return null;
            }
            Picture("room_breach.png");
            while (_turned < 400f)
            {
                Turn();
                Meanwhile();
                yield return null;
            }
            yield return Wait(0.5f); // the game looks at what was found four times a second

            Debug.Log(Findings());
            foreach (var found in _root.Rig.Origin.TrackablesParent.GetComponentsInChildren<ARPlane>())
                Assert.IsTrue(found.GetComponent<MeshRenderer>().forceRenderingOff, "a surface is still drawn when the scan is over");
            Assert.AreEqual(0f, InRoom(new Vector3(0f, scan.FloorY, 0f)).y, 0.03f, "the floor is not where it is");
            int real = 0;
            foreach (var wall in scan.Walls)
                if (OnWall(Told(wall), wall.Center, wall.Normal, new Rect(-wall.HalfWidth, -wall.HalfHeight, wall.HalfWidth * 2f, wall.HalfHeight * 2f), 0.15f)) real++;
            Assert.GreaterOrEqual(real, 3, "walls that were looked at are missing");

            // The big one's hole is taller than the table: it does not open there even while the player looks at it.
            for (float t = 0f; t < 0.4f; t += Time.deltaTime)
            {
                LookAt(_root.Rig.Origin.TrackablesParent.TransformPoint(Table.center));
                Meanwhile();
                yield return null;
            }
            for (int i = 0; i < 40; i++)
                if (_root.Pve.Place(_root.Pve.DefinitionFor(EnemyKind.Breacher), out var at, out var way) != BreachSize.Floor)
                    Assert.IsTrue(OnWall(BreachSize.Breacher, at, way * Vector3.forward), "the big hole is in the table");

            // Nor does any open in the next room, whose walls the phone may know as well.
            var beyond = _root.Rig.Origin.TrackablesParent.TransformPoint(new Vector3(Size.x * 0.5f + 1.5f, 1.3f, 0f));
            for (float t = 0f; t < 0.4f; t += Time.deltaTime)
            {
                LookAt(beyond);
                Meanwhile();
                yield return null;
            }
            scan.Walls.Add(new RoomWall { Center = beyond, Normal = Vector3.left, Right = Vector3.Cross(Vector3.up, Vector3.left), HalfWidth = 2f, HalfHeight = 1.3f });
            int inWalls = 0;
            for (int i = 0; i < 60; i++)
            {
                var hole = _root.Pve.Place(_root.Pve.DefinitionFor((EnemyKind)(i % 3)), out var at, out var way);
                if (hole == BreachSize.Floor) continue;
                OnWall(hole, at, way * Vector3.forward);
                inWalls++;
            }
            Assert.Greater(inWalls, 40, "hardly any hole finds a place in a wall");

            // And the drones are hit where the phone points.
            Hold(true);
            Enemy target = null;
            for (double end = Time.realtimeSinceStartupAsDouble + 120.0; target == null || target.IsAlive; )
            {
                if (Time.realtimeSinceStartupAsDouble > end) Fail("no drone falls");
                if (target == null) target = Nearest();
                if (target != null) LookAt(target.transform.position);
                Meanwhile();
                yield return null;
            }
            Hold(false);
            Debug.Log("[room] " + _holes.Count + " breaches, all of them on the walls");
            yield return LeaveByMenu();
            yield return At(RfMenu.Home);

            // Once more in the same room, which the phone still knows; and then with friends.
            yield return Press(Labelled("home.pve"), "DEFEND THE ROOM, once more");
            float began = Time.realtimeSinceStartup;
            yield return Until(() => { Turn(); return _root.Pve.IsPlaying; }, 30f, "the second run does not start");
            Debug.Log("[room] the second scan took " + (Time.realtimeSinceStartup - began).ToString("0.0") + " s, " + scan.Walls.Count + " walls");
            Assert.AreEqual(0f, InRoom(new Vector3(0f, scan.FloorY, 0f)).y, 0.03f, "the floor is not where it was");
            yield return InPlay();
            _holes.Clear();
            yield return Until(() => { Turn(); HolesOnWalls(); return _holes.Count > 0; }, 60f, "no drone breaks through a wall in the second run");
            yield return LeaveByMenu();
            yield return At(RfMenu.Home);
            yield return Press(Labelled("home.friends"), "PLAY WITH FRIENDS");
            yield return At(RfMenu.Friends);
            yield return Until(() => { Turn(); return scan.HasFloor && scan.Walls.Count >= RoomScan.WallsWanted; }, 30f, "the room is not found again with friends");
            NoFaults();
        }

        /// <summary>Shots stay where the phone points, on the wall that was found, in the colour that its camera sees there.</summary>
        private IEnumerator ShotsAtTheBlueWall()
        {
            var scan = _root.Scanner;
            int blue = -1;
            for (double end = Time.realtimeSinceStartupAsDouble + 20.0; blue < 0; blue = scan.Walls.FindIndex(w => w.Normal.x < -0.9f))
            {
                if (Time.realtimeSinceStartupAsDouble > end) Fail("the wall on the right is not found");
                Point(Quaternion.Euler(10f, 80f + 10f * Mathf.Sin(4f * Time.time), 0f));
                yield return null;
            }
            Vector3 at = scan.Walls[blue].Center;
            for (float t = 0f; t < 0.3f; t += Time.deltaTime)
            {
                LookAt(at);
                yield return null;
            }
            var met = new List<RaycastHit>();
            Action<RaycastHit, Vector3> meets = (hit, way) => { if (hit.collider.gameObject.layer == Layers.Room) met.Add(hit); };
            Gun.Impact += meets;
            Hold(true);
            for (double end = Time.realtimeSinceStartupAsDouble + 20.0; met.Count < 4; )
            {
                if (Time.realtimeSinceStartupAsDouble > end) Fail("the shots do not meet the wall");
                LookAt(at);
                yield return null;
            }
            Hold(false);
            Gun.Impact -= meets;
            foreach (var hit in met)
            {
                Assert.IsTrue(OnWall("the shot at " + InRoom(hit.point).ToString("0.00"), hit.point, hit.normal, new Rect(), 0.02f), "the shot is in the table");
                Assert.Less(Vector3.Distance(hit.point, at), 0.4f, "the shot is not where the phone points");
            }
            Assert.GreaterOrEqual(ImpactDecals.Instance.Count, met.Count, "the shots leave no marks");
            Vector3 seen = _root.Effects.Colour.Centre;
            Debug.Log("[room] the blue wall is " + seen.ToString("0.000") + " to the game, white is " + _root.Effects.Colour.White.ToString("0.000"));
            Assert.Greater(seen.z, seen.x * 1.3f, "the marks do not have the colour of the wall they are on");
            Picture("room_marks.png");
        }

        /// <summary>
        /// Alone, a player can take the photographed room in place of their own (DECISIONS 206): the camera goes off, the
        /// fingers walk and turn, and nothing that was found in the real room is in the way. The own room is looked for anew
        /// after that, and friends always meet in it.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator TheVirtualRoomAndBack()
        {
            Photographed();
            yield return Accept(false);
            var rig = _root.Rig;
            var scan = _root.Scanner;
            _model.SetActive(true);
            yield return Press(Labelled("home.cam"), "CAM MODE");
            yield return Taken();
            yield return InPlay();
            yield return Until(() => { Turn(); return scan.HasFloor && scan.Walls.Count >= RoomScan.WallsWanted; }, 30f, "the own room is not found");
            Assert.IsNull(rig.Look, "the fingers turn a player whose phone does");
            Assert.IsFalse(_root.Hud.Walks, "the fingers walk a player who does that on foot");
            yield return LeaveByMenu();
            yield return At(RfMenu.Home);

            yield return Choose(1, "VIRTUAL ROOM");
            yield return Press(Labelled("home.pve"), "DEFEND THE ROOM, in the virtual room");
            yield return Until(() => _root.Pve.IsPlaying, 10f, "the run does not start");
            yield return InPlay();
            rig.WorldCamera.cullingMask &= ~(1 << RoomLayer); // the simulation shows its room to the game's own camera when it stops
            Assert.AreEqual("Left thumb walks, right thumb turns", Text("toast-text"), "nobody says how to move");
            Picture("room_virtual_first.png");
            yield return Until(() => !_root.Rehearsal.Running, 30f, "the rehearsal does not end");
            Assert.IsFalse(rig.SessionStarted, "the camera is still on");
            Assert.IsNotNull(rig.Look, "nobody can turn");
            Assert.AreEqual(PhotoRoom.LensHeight, Eye.position.y - scan.FloorY, 0.01f, "the player does not stand on the floor");
            foreach (var found in rig.Origin.TrackablesParent.GetComponentsInChildren<ARPlane>(true))
                Assert.IsFalse(found.gameObject.activeInHierarchy, "a wall of the real room is still there");
            var glass = Touched();

            // The left thumb walks, the right one turns.
            int steps = 0;
            rig.Stepped += _ => steps++;
            Rect all = Named("hud").worldBound;
            Vector2 left = new Vector2(all.width * 0.22f, all.height * 0.6f), right = new Vector2(all.width * 0.55f, all.height * 0.4f);
            Vector3 from = Eye.position;
            Finger(0, TouchPhase.Began, left);
            Finger(0, TouchPhase.Moved, left + new Vector2(0f, -100f));
            yield return Until(() => Flat(Eye.position - from).magnitude > 0.4f, 20f, "the left thumb does not walk");
            Assert.Less(Vector3.Angle(Flat(Eye.position - from), Flat(Eye.forward)), 2f, "the player does not go the way they look");
            float yaw = Eye.eulerAngles.y;
            Finger(1, TouchPhase.Began, right);
            Finger(1, TouchPhase.Moved, right + new Vector2(-120f, 0f));
            yield return Wait(0.3f);
            Assert.Less(Mathf.DeltaAngle(yaw, Eye.eulerAngles.y), -10f, "the right finger does not turn the player");
            Assert.IsTrue(Shown(Named("stick")), "there is no move stick");
            Picture("room_virtual.png");
            Finger(1, TouchPhase.Ended, right + new Vector2(-120f, 0f));
            yield return Until(() => steps > 0, 20f, "the player walks without a sound");
            Finger(0, TouchPhase.Ended, left + new Vector2(0f, -100f));
            yield return HelpsTheThumb(right);
            InputSystem.RemoveDevice(glass);

            // The drones come out of this room's walls, and fall.
            var ways = new HashSet<Vector3>();
            foreach (var wall in scan.Walls) ways.Add(wall.Normal);
            Enemy target = null;
            WallBreach hole = null;
            Hold(true);
            for (double end = Time.realtimeSinceStartupAsDouble + 90.0; target == null || target.IsAlive; )
            {
                if (Time.realtimeSinceStartupAsDouble > end) Fail("no drone falls");
                foreach (var h in _root.Pve.GetComponentsInChildren<WallBreach>()) if (hole == null && !h.IsIdle && h.Size != BreachSize.Floor) hole = h;
                if (target == null) target = Nearest();
                if (target != null) Face(rig.Look, target.transform.position);
                yield return null;
            }
            Hold(false);
            if (hole != null) Assert.IsTrue(ways.Any(n => Vector3.Angle(n, hole.transform.forward) < 1f), "the hole is in no wall of this room");
            Debug.Log("[room] a drone fell in the virtual room" + (hole == null ? ", it came through the floor" : ""));
            yield return LeaveByMenu();
            yield return At(RfMenu.Home);

            // Back in the own room, which the phone looks for from the beginning.
            yield return Choose(0, "YOUR ROOM");
            yield return Press(Labelled("home.pve"), "DEFEND THE ROOM, in the own room");
            yield return Until(() => ARSession.state == ARSessionState.SessionTracking, 20f, "the camera does not come back");
            Assert.IsTrue(scan.IsScanning, "the room is not looked for");
            Assert.IsNull(rig.Look, "the fingers still turn the player");
            yield return Until(() => { Turn(); return _root.Pve.IsPlaying; }, 40f, "the run in the own room does not start");
            yield return InPlay();
            Assert.IsFalse(_root.Hud.Walks || Shown(Named("stick")), "the move stick is still there");
            Assert.Less(Vector3.Distance(InRoom(Eye.position), _phone.position), 0.1f, "the game's camera is not where the phone is" + Findings());
            Assert.AreEqual(0f, InRoom(new Vector3(0f, scan.FloorY, 0f)).y, 0.03f, "the floor is not where it is");
            Assert.GreaterOrEqual(scan.Walls.Count, RoomScan.WallsWanted, "the walls are not found again");
            foreach (var wall in scan.Walls)
                OnWall(Told(wall), wall.Center, wall.Normal, new Rect(-wall.HalfWidth, -wall.HalfHeight, wall.HalfWidth * 2f, wall.HalfHeight * 2f), 0.15f);
            Assert.IsFalse(_root.Weapon.Motion.Stowed, "the weapon stays away after the scan");
            yield return Wait(1f); // it comes up
            Picture("room_again.png");
            yield return LeaveByMenu();
            yield return At(RfMenu.Home);

            // With the virtual room chosen, friends still meet in the real one.
            yield return Choose(1, "VIRTUAL ROOM");
            yield return Press(Labelled("home.friends"), "PLAY WITH FRIENDS");
            yield return At(RfMenu.Friends);
            Assert.IsTrue(rig.SessionStarted && !rig.InVirtualRoom, "friends would meet in the virtual room");
            NoFaults();
        }

        /// <summary>
        /// What a thumb that aims gets (DECISIONS 209): on a drone the view turns slower and goes along, but only with a
        /// finger on the glass; over the sights it is closer. All with a drone that stays where the test puts it. The finger is
        /// the first one, which the glass knows of: the game lets go of one that is not on it.
        /// </summary>
        private IEnumerator HelpsTheThumb(Vector2 right)
        {
            var look = _root.Rig.Look;
            var lens = _root.Rig.WorldCamera;
            const float drawn = 5f, plain = drawn * 0.11f; // so little that it is a finger that aims, however fast the frames come
            float yaw = 0f, turned = 0f;
            IEnumerator Turned()
            {
                yaw = Eye.eulerAngles.y;
                look.Turn(new Vector2(drawn, 0f));
                yield return null;
                yield return null;
                turned = Mathf.DeltaAngle(yaw, Eye.eulerAngles.y);
            }
            Enemy target = null;
            yield return Until(() => (target = Nearest()) != null, 60f, "no drone comes");
            var still = new List<Enemy>();
            // All drones that are there by now stand behind the player, but for this one if it is wanted ahead.
            void Stand(bool ahead)
            {
                foreach (var e in _root.Pve.GetComponentsInChildren<Enemy>())
                {
                    if (e.enabled) still.Add(e);
                    e.enabled = false;
                    e.transform.position = Eye.position + Eye.forward * (ahead && e == target ? 1.8f : -1.5f);
                }
            }
            try
            {
                look.Home();
                for (int i = 0; i < 3; i++) yield return null;
                Stand(false);
                for (int i = 0; i < 3; i++) yield return null;
                yield return Turned();
                Assert.AreEqual(plain, turned, 0.01f, "with no drone near, a finger turns the player as ever");
                Stand(true);
                for (int i = 0; i < 3; i++) yield return null;
                Assert.IsTrue(_root.Pve.AimedAt() == target, "the drone in the crosshair is not found");
                yield return Turned();
                Assert.AreEqual(plain * AimHelp.Slow, turned, 0.01f, "the view does not turn slower on a drone");

                // It goes by: with no finger on the glass the view stands, with one it goes along.
                foreach (bool finger in new[] { false, true })
                {
                    Stand(true);
                    if (finger) Finger(0, TouchPhase.Began, right);
                    for (int i = 0; i < 3; i++) yield return null;
                    yaw = Eye.eulerAngles.y;
                    for (int i = 0; i < 16; i++)
                    {
                        target.transform.RotateAround(Eye.position, Vector3.up, 0.25f);
                        yield return null;
                    }
                    yield return null;
                    Assert.AreEqual(finger ? 4f * AimHelp.Along : 0f, Mathf.DeltaAngle(yaw, Eye.eulerAngles.y), 0.1f, finger ? "the view does not go along with the drone" : "the view goes after the drone by itself");
                }
                Finger(0, TouchPhase.Ended, right);

                // Switched off in the settings; and the turning speed that is chosen there.
                Menu.State.AimHelp = false;
                Stand(true);
                for (int i = 0; i < 3; i++) yield return null;
                yield return Turned();
                Assert.AreEqual(plain, turned, 0.01f, "the help goes on after it was switched off");
                Menu.State.TurnSpeed = 2;
                yield return null;
                yield return Turned();
                Assert.AreEqual(plain * AimHelp.Speed(2), turned, 0.01f, "the turning speed is not the chosen one");
                Menu.State.TurnSpeed = 1;

                // Over the sights the view is closer, and a finger turns it as much slower.
                float open = lens.fieldOfView, closer = 1f + (_root.Weapon.Controller.Definition.AimZoom - 1f) * 0.5f;
                float near = 2f * Mathf.Rad2Deg * Mathf.Atan(Mathf.Tan(open * 0.5f * Mathf.Deg2Rad) / closer);
                Assert.AreEqual(45f, open, 0.01f, "the photographed room is not seen as it was taken");
                _root.Input.Aiming = true;
                yield return Until(() => Mathf.Abs(lens.fieldOfView - near) < 0.01f, 5f, "the view does not come closer over the sights");
                yield return Wait(0.5f);
                Picture("room_virtual_aimed.png");
                yield return Turned();
                Assert.AreEqual(plain / closer, turned, 0.01f, "the closer view turns as fast as the open one");
                _root.Input.Aiming = false;
                yield return Until(() => lens.fieldOfView == open || Mathf.Abs(lens.fieldOfView - open) < 0.01f, 5f, "the view stays closer");
            }
            finally
            {
                Menu.State.AimHelp = true;
                Menu.State.TurnSpeed = 1;
                foreach (var e in still) e.enabled = true;
            }
        }

        /// <summary>Whose room the solo modes are played in: the two halves of the switch on the home screen.</summary>
        private IEnumerator Choose(int room, string what)
        {
            yield return Press(Menu.Shell.Current.Q<RfSegmented>().Query(className: "rf-seg__item").AtIndex(room), what);
            Assert.AreEqual(room == 1, Menu.State.VirtualRoom, what + " is not taken");
            Assert.AreEqual(room, PlayerPrefs.GetInt("rf.solo.virtualroom", -1), what + " is not kept");
        }

        /// <summary>A touchscreen somebody has a finger on, which is what brings the move stick anywhere but on a phone.</summary>
        private Touchscreen Touched()
        {
            var settings = InputSystem.settings;
            var behind = settings.backgroundBehavior;
            var editor = settings.editorInputBehaviorInPlayMode;
            _back.Add(() => { settings.backgroundBehavior = behind; settings.editorInputBehaviorInPlayMode = editor; });
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var glass = InputSystem.AddDevice<Touchscreen>();
            _back.Add(() => { if (glass.added) InputSystem.RemoveDevice(glass); }); // a finger left on it keeps the results of later tests shut
            InputSystem.QueueStateEvent(glass, new TouchState { touchId = 1, phase = UnityEngine.InputSystem.TouchPhase.Began, position = Vector2.one, pressure = 1f });
            return glass;
        }

        /// <summary>A finger on the play screen, handed to it directly (FingerTests has it come the whole way).</summary>
        private void Finger(int number, TouchPhase phase, Vector2 at)
        {
            var hud = Named("hud");
            var touch = new Touch { fingerId = number, phase = phase, position = at, pressure = 1f, maximumPossiblePressure = 1f, tapCount = 1 };
            if (phase == TouchPhase.Began) using (var e = PointerDownEvent.GetPooled(touch)) { e.target = hud; hud.SendEvent(e); }
            else if (phase == TouchPhase.Moved) using (var e = PointerMoveEvent.GetPooled(touch)) { e.target = hud; hud.SendEvent(e); }
            else using (var e = PointerUpEvent.GetPooled(touch)) { e.target = hud; hud.SendEvent(e); }
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        /// <summary>Turns the player with a finger's own measure until they look at it.</summary>
        private void Face(EditorLookCamera look, Vector3 world)
        {
            const float degrees = 0.11f; // for a unit of the screen
            Vector3 to = Quaternion.LookRotation(world - Eye.position).eulerAngles, now = Eye.eulerAngles;
            look.Turn(new Vector2(Mathf.DeltaAngle(now.y, to.y), Mathf.DeltaAngle(now.x, to.x)) / degrees);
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

            // The screen with the code on it, in the friend's room.
            var glass = new Pose(host.position + host.right * fromLens.x + host.up * fromLens.y, host.rotation);
            ShowSyncCode(glass);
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
                Scan(glass, 0.5f);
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

        /// <summary>
        /// A guest's whole way into a match, with nothing but the camera: the join code on a friend's phone, the connection it
        /// tells of, the sync code, and then the friend is seen and hit where they stand.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator IntoAFriendsRoom()
        {
            if (NetSession.LocalLanAddress() == null) Assert.Ignore("this machine has no address in a local network to open a room on");
            yield return Accept(false);
            _root.Rig.Origin.CameraYOffset = 0f; // as in TheSyncCode
            var stands = new Vector3(1.6f, Eyes, 1.2f);
            _friend = Friend.At(stands, new Vector3(-0.4f, 1.1f, -0.6f));
            Assert.IsTrue(_friend.Session.Host("NOAM", PlayerFlags.None), "the room does not open");
            _friend.Enter();
            Figure(_model.transform, stands + new Vector3(0.24f, 0f, 0.18f));

            // A phone shows the one code after the other. Here both are in the room, side by side.
            Pose join = new Pose(new Vector3(-0.5f, 1.2f, 0.7f), Quaternion.Euler(20f, -25f, 3f)), sync = new Pose(new Vector3(0.6f, 1.15f, 0.8f), Quaternion.Euler(26f, 25f, -4f));
            ShowJoinCode(join, _friend.Session.HostInfo);
            ShowSyncCode(sync);
            _friend.Session.PlayerJoined += (id, _) =>
            {
                if (id == _friend.Session.LocalPlayerId) return;
                var w = _friend.Session.Begin(NetMsg.Origin); // MpFlow.SendOrigin: the screen is the origin, this is how it leans
                w.Vec(default);
                w.F32(0f);
                w.Vec(SharedOrigin.ToV3(new Vector3(sync.right.y, sync.up.y, -sync.forward.y)));
                w.U8(0);
                w.U8(1);
                _friend.Session.SendTo(id, w, true);
            };

            _model.SetActive(true);
            yield return Press(Labelled("home.friends"), "PLAY WITH FRIENDS");
            yield return Taken();
            yield return At(RfMenu.Friends);
            yield return Press(Labelled("friends.join"), "JOIN");
            yield return At(RfMenu.Scan);
            for (int i = 0; i < 3; i++)
            {
                Scan(join, 0.3f);
                yield return null;
            }
            Picture("room_join.png");
            var room = _root.Mp.GetComponentInChildren<NetSession>();
            float began = Time.realtimeSinceStartup;
            yield return Until(() => { Scan(join, 0.3f); return room.IsActive; }, 30f, "the join code is not read");
            float read = Time.realtimeSinceStartup - began;
            yield return Until(() => { Scan(join, 0.3f); return room.LocalPlayerId > 0; }, 15f, "the room is not reached");
            Assert.IsFalse(SharedOrigin.Anchored, "the room is shared before the sync code was seen");
            began = Time.realtimeSinceStartup;
            yield return Until(() => { Scan(sync, 0.35f); return SharedOrigin.Anchored; }, 30f, "the sync code is not read");
            Debug.Log("[room] the join code was read in " + read.ToString("0.0") + " s, the sync code in " + (Time.realtimeSinceStartup - began).ToString("0.0") + " s");
            Assert.Less(Vector3.Distance(SharedOrigin.ToWorld(Vector3.zero), sync.position), 0.02f, "the origin is not on the friend's screen");
            Assert.Less(Vector3.Angle(SharedOrigin.ToWorld(Quaternion.identity) * Vector3.forward, OriginMarker.Heading(sync.right, -sync.forward)), 1.5f, "the origin faces another way than the friend's screen");
            yield return At(RfMenu.Lobby);
            Assert.AreEqual(2, Menu.State.Players.Count);

            // The friend starts, and the guest walks back into the room.
            int host = _friend.Session.LocalPlayerId;
            var match = _root.Mp.GetComponentInChildren<NetMatch>();
            _friend.Match.HostStart(GameModeKind.TeamDeathmatch);
            yield return Walk(new Vector3(-0.7f, Eyes, -0.8f), Chest(stands));
            yield return InPlay();
            RemotePlayer friend = null;
            yield return Until(() => match.IsLive && match.Remotes.TryGetValue(host, out friend) && friend.Tracked && !match.Views[host].Protected, 20f, "the friend is nowhere to be seen");
            Assert.Less(Vector3.Distance(friend.DevicePosition, stands), 0.05f, "the friend is not seen where they stand");
            Hold(true);
            yield return Until(() => { LookAt(Chest(stands)); return match.Views[host].Health < 100f; }, 15f, "the shots do nothing to the friend");
            Picture("room_match.png");
            yield return Until(() => { LookAt(Chest(stands)); return match.Views[host].Deaths == 1; }, 20f, "the friend does not go down");
            Hold(false);
            Assert.AreNotEqual(LifeState.Alive, _friend.Match.Local.Life, "the friend's own phone knows nothing of it");
            Assert.IsNull(_friend.Ended, "the friend's room has closed");

            _friend.Leave();
            yield return At(RfMenu.Results);
            NoFaults();
        }

        /// <summary>
        /// The other side of it, the one who opens the room: both bases are put on the floor this phone has found, and not on a
        /// table; the friend stands on it too; and who goes down walks through the room to their base.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator ARoomForAFriend()
        {
            if (NetSession.LocalLanAddress() == null) Assert.Ignore("this machine has no address in a local network to open a room on");
            yield return Accept(false);
            _root.Rig.Origin.CameraYOffset = 0f; // the friend's phone knows nothing of it either
            var stands = new Vector3(1.6f, Eyes, 1.2f);
            Figure(_model.transform, stands + new Vector3(0.24f, 0f, 0.18f));
            _model.SetActive(true);
            yield return Press(Labelled("home.friends"), "PLAY WITH FRIENDS");
            yield return Taken();
            yield return At(RfMenu.Friends);
            yield return Press(Labelled("friends.host"), "HOST");
            yield return At(RfMenu.Lobby);
            var match = _root.Mp.GetComponentInChildren<NetMatch>();
            _friend = Friend.At(stands, new Vector3(-0.4f, 1.1f, -0.6f));
            _friend.Join(_root.Mp.GetComponentInChildren<NetSession>(), "NOAM");
            yield return Until(() => { Turn(); return Menu.State.Players.Count == 2; }, 15f, "the friend is not in the lobby");
            yield return Press(Menu.Shell.PrimaryButton, "SHOW SYNC CODE");
            yield return Until(() => Shown(Named("mp-marker-done")), 5f, "the sync code does not show");
            yield return Press(Named("mp-marker-done"), "DONE");
            yield return At(RfMenu.Lobby);

            yield return Press(Menu.Shell.PrimaryButton, "PLACE THE BASES");
            yield return At(RfMenu.Bases);
            yield return Until(() => { Turn(); return _root.Scanner.HasFloor; }, 30f, "the floor is not found");
            Vector3 own = new Vector3(-1.2f, 0f, -0.9f), other = new Vector3(1.4f, 0f, 0.9f);
            yield return Walk(new Vector3(0.2f, Eyes, 0f), own);
            yield return Aim(new Vector3(Table.center.x, Table.max.y, Table.center.z), "bases.no_floor", "a base can be put on the table");
            yield return Aim(own, null, "there is no place for a base on the free floor");
            yield return Press(Menu.Shell.PrimaryButton, "PLACE, for the first base");
            yield return Aim(own + new Vector3(1.6f, 0f, 0.5f), "bases.too_close", "the second base can be put on the first");
            yield return Aim(other, null, "there is no place for the second base");
            Picture("room_bases.png");
            yield return Press(Menu.Shell.PrimaryButton, "PLACE, for the second base");
            yield return At(RfMenu.Lobby);
            Assert.Less(Vector3.Distance(InRoom(SharedOrigin.ToWorld(match.BaseAlpha)), own), 0.05f, "the first base is not where the camera pointed");
            Assert.Less(Vector3.Distance(InRoom(SharedOrigin.ToWorld(match.BaseBravo)), other), 0.05f, "the second base is not where the camera pointed");
            yield return Press(Menu.Shell.PrimaryButton, "START");
            yield return InPlay();

            int id = _friend.Session.LocalPlayerId;
            RemotePlayer friend = null;
            yield return Until(() => { LookAt(Chest(stands)); return match.IsLive && match.Remotes.TryGetValue(id, out friend) && friend.Tracked && !match.Local.Protected; }, 20f, "the friend is nowhere to be seen");
            Assert.Less(Vector3.Distance(friend.DevicePosition, stands), 0.05f, "the friend is not seen where they stand");
            Assert.AreEqual(0f, InRoom(friend.BodyBottom).y, 0.03f, "the friend does not stand on the floor");
            _friend.Eye.transform.rotation = Quaternion.LookRotation(Chest(_phone.position) - stands);
            _friend.Input.FireHeld = true;
            yield return Until(() => match.Local.Life != LifeState.Alive, 20f, "the friend's shots do nothing");
            _friend.Input.FireHeld = false;
            yield return Until(() => match.Local.Life == LifeState.WalkingBack, 15f, "the kill-cam does not end");
            LookAt(own);
            yield return Wait(0.5f);
            Picture("room_back.png");
            yield return Walk(new Vector3(own.x, Eyes, own.z), Chest(stands));
            yield return Until(() => match.Local.Life == LifeState.Alive, 20f, "at their own base and not back in");
            yield return InPlay();

            _friend.Leave();
            yield return At(RfMenu.Results);
            NoFaults();
        }
    }
}
#endif
