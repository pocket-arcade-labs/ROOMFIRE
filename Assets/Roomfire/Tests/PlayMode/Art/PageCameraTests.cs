using System.Collections;
using System.IO;
using NUnit.Framework;
using Roomfire.CameraRig;
using Roomfire.Enemies;
using Roomfire.UI.V2;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Roomfire.Tests.Art
{
    /// <summary>
    /// The player's own room in the browser version (DECISIONS 218), with a made-up page in place of tools/web/index.html:
    /// it hands over a view of the photographed room, a small copy of it and how the phone is held.
    /// </summary>
    [PrebuildSetup(typeof(WeaponSnapshotTests))]
    public sealed class PageCameraTests : PlayedGame
    {
        private const float Angle = 38f; // what the page says of the lens, top to bottom (degrees)

        private Texture2D _all;
        private RenderTexture _seen;
        private float _yaw = 130f, _pitch = 12f; // how the phone is held; north has nothing to do with the room
        private int _asked, _taken;

        protected override void Ending()
        {
            if (_all != null) Object.Destroy(_all);
            if (_seen != null) Object.Destroy(_seen);
        }

        /// <summary>What the page does for each picture. Without a texture there is nothing to put it in: the menu is up.</summary>
        private int Hand(int texture, float[] told, byte[] small)
        {
            _asked++;
            if (texture == 0) return 0;
            _taken++;
            float wide = 2f * Mathf.Rad2Deg * Mathf.Atan(Mathf.Tan(Angle * 0.5f * Mathf.Deg2Rad) * Width / Height);
            var part = new Vector2(wide / 360f, Angle / 180f);
            var was = RenderTexture.active;
            Graphics.Blit(_all, _seen, part, new Vector2(_yaw / 360f, 0.5f - _pitch / 180f) - part * 0.5f);
            RenderTexture.active = was;
            var phone = Phone;
            told[0] = told[3] = 0.5f; // the engine's own textures begin at the foot
            told[1] = told[2] = 0f;
            told[4] = Angle;
            told[5] = phone.x;
            told[6] = phone.y;
            told[7] = phone.z;
            told[8] = phone.w;
            for (int i = 0; i < small.Length; i += 4)
            {
                small[i] = 120;
                small[i + 1] = 96;
                small[i + 2] = 58;
                small[i + 3] = 255;
            }
            return PageCamera.HasPicture | PageCamera.HasSmall | PageCamera.HasTurn;
        }

        private Quaternion Phone => Quaternion.Euler(_pitch, _yaw, 0f);

        private IEnumerator Choose(int room, string what) =>
            Press(Menu.Shell.Current.Q<RfSegmented>().Query(className: "rf-seg__item").AtIndex(room), what);

        [UnityTest, Timeout(600000)]
        public IEnumerator ThePlayersOwnRoomBehindTheWeapon()
        {
            Photographed();
            _all = new Texture2D(2, 2, TextureFormat.RGB24, false, true) { wrapModeU = TextureWrapMode.Repeat }; // plain bytes, as from a browser
            Assert.IsTrue(_all.LoadImage(File.ReadAllBytes(Path.Combine(Application.dataPath, "../tools/web/room.jpg")), true));
            _seen = new RenderTexture(1280, 590, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            yield return Accept(false);
            var rig = _root.Rig;
            rig.Look.enabled = true;
            _root.Hud.MoveByFinger(rig.Look.Turn); // GameRoot does so in a browser
            Assert.IsFalse(Shown(Menu.Shell.Current.Q<RfSegmented>()), "there is a room to choose without a camera");
            Assert.IsTrue(rig.InVirtualRoom, "without a camera everybody is in the photographed room");

            // The page has the camera: the own room can be chosen, and is.
            _root.OnPageCamera(true);
            rig.Page.Source = Hand;
            rig.Page.Draw(_seen);
            rig.Look.Hold(Phone); // the page says so by BrowserPage as long as there is no picture
            yield return Wait(0.5f);
            Assert.IsTrue(Shown(Menu.Shell.Current.Q<RfSegmented>()), "the own room cannot be chosen");
            Assert.IsFalse(Menu.State.VirtualRoom, "the own room is not chosen");
            Assert.IsTrue(_asked > 0 && _taken == 0, "the page's camera would go off in the menu, or work for nothing: " + _asked + ", " + _taken);

            yield return Press(Labelled("home.pve"), "DEFEND THE ROOM");
            yield return Until(() => _root.Pve.IsPlaying, 10f, "the run does not start");
            yield return InPlay();
            Assert.AreEqual("Face a wall, then turn with the phone", Text("toast-text"), "nobody says how to stand");
            Assert.IsTrue(rig.OnPage && !rig.InVirtualRoom, "it is not the own room");
            Assert.IsFalse(_root.Hud.Walks, "a thumb would walk, and the picture would stay");
            yield return Until(() => !_root.Rehearsal.Running, 30f, "the rehearsal does not end");
            Assert.AreEqual(Angle, rig.WorldCamera.fieldOfView, 0.01f, "the game does not look through the lens of the page's camera");
            Assert.Less(Mathf.Abs(Mathf.DeltaAngle(0f, Eye.eulerAngles.y)), 0.1f, "the first wall is not where the player faces");
            Assert.AreEqual(_pitch, Mathf.DeltaAngle(0f, Eye.eulerAngles.x), 0.1f, "the view is not tilted as the phone is");
            Assert.AreEqual(RoomScanner.AssumedEyeHeight, Eye.position.y - _root.Scanner.FloorY, 0.01f, "the floor is not under the player");
            Assert.AreEqual(4, _root.Scanner.Walls.Count);
            yield return Wait(1f);
            Color light = rig.MainLight.color;
            Assert.Greater(light.r, light.b + 0.1f, "the light on the weapon is not the room's warm one: " + light);
            Picture("page_1_first.png");

            // The phone turns: so does the view, and the phone goes round the player with it.
            Vector3 from = Eye.position;
            _yaw += 50f;
            yield return null;
            yield return null;
            Assert.AreEqual(50f, Mathf.DeltaAngle(0f, Eye.eulerAngles.y), 0.1f, "the view does not turn with the phone");
            Assert.That(Vector3.Distance(from, Eye.position), Is.InRange(0.2f, 0.4f), "the phone does not go round with the player");
            float north = _yaw - Eye.eulerAngles.y;
            void Face(Vector3 place, float beside)
            {
                Vector3 to = Quaternion.LookRotation(place - Eye.position).eulerAngles;
                _yaw = to.y + north + beside;
                _pitch = Mathf.DeltaAngle(0f, to.x);
            }

            // Drones break through the walls, and fall.
            WallBreach hole = null;
            Enemy target = null;
            bool fell = false;
            Hold(true);
            for (double end = Time.realtimeSinceStartupAsDouble + 120.0; !fell || hole == null || hole.IsOpening; )
            {
                if (Time.realtimeSinceStartupAsDouble > end) Fail("no drone falls, or none comes through a wall");
                if (hole != null && hole.IsIdle) hole = null;
                foreach (var h in _root.Pve.GetComponentsInChildren<WallBreach>()) if (hole == null && !h.IsIdle && h.Size != BreachSize.Floor) hole = h;
                if (target != null && !target.IsAlive) fell = true;
                if (target == null || !target.IsAlive) target = Nearest();
                if (target != null) Face(target.transform.position, 0f);
                yield return null;
            }
            Hold(false);
            foreach (float beside in new[] { 0f, 14f })
            {
                Vector3 at = hole.transform.position;
                for (int i = 0; i < 3; i++)
                {
                    Face(at, beside);
                    yield return null;
                }
                Picture(beside == 0f ? "page_2_hole.png" : "page_3_hole_beside.png");
            }
            yield return LeaveByMenu();
            yield return At(RfMenu.Home);
            int taken = _taken, asked = _asked;
            yield return Wait(0.3f);
            Assert.IsTrue(_taken == taken && _asked > asked, "after the run the page is asked for pictures nobody sees, or its camera goes off");

            // The photographed room, with its stick, is still there. Nobody asks the page meanwhile, which then stops its camera.
            yield return Choose(1, "VIRTUAL ROOM");
            yield return Press(Labelled("home.cam"), "CAM MODE, in the virtual room");
            yield return InPlay();
            Assert.IsTrue(rig.InVirtualRoom && _root.Hud.Walks, "it is not the photographed room, or nobody can walk in it");
            Assert.AreEqual(Gun.Stats.MagazineSize, Gun.AmmoInMag, "Cam Mode begins with what the run before it has left in the magazine");
            Assert.AreEqual(PhotoRoom.LensHeight, Eye.position.y - _root.Scanner.FloorY, 0.01f, "the player does not stand where the photographer stood");
            asked = _asked;
            yield return Wait(0.7f);
            Assert.AreEqual(asked, _asked, "the page is still asked");
            light = rig.MainLight.color;
            Assert.AreEqual(light.r, light.b, 0.01f, "the own room's light is still on the weapon: " + light);
            Picture("page_4_photographed.png");
            yield return LeaveByMenu();
            yield return At(RfMenu.Home);

            // The camera goes away in the middle of it: another app has taken it, or the player has.
            yield return Choose(0, "YOUR ROOM");
            yield return Press(Labelled("home.cam"), "CAM MODE, in the own room");
            yield return InPlay();
            Assert.IsTrue(rig.OnPage && _taken > taken, "the own room does not come back");
            yield return Wait(0.7f);
            Picture("page_5_cam_mode.png");
            _root.OnPageCamera(false);
            yield return At(RfMenu.Home);
            yield return Wait(0.5f);
            Assert.IsFalse(Shown(Menu.Shell.Current.Q<RfSegmented>()), "a room without a camera can still be chosen");
            yield return Press(Labelled("home.cam"), "CAM MODE, without the camera");
            yield return InPlay();
            Assert.IsTrue(rig.InVirtualRoom && _root.Hud.Walks, "without the camera it is not the photographed room as before");
            NoFaults();
        }
    }
}
