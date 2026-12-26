using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Roomfire.CameraRig;
using Roomfire.UI;
using Roomfire.UI.V2;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

namespace Roomfire.Tests.Art
{
    /// <summary>
    /// The game's buttons under a finger as a phone has it: on a touchscreen and through the input package. It comes
    /// down, moves a little, as every finger does, and goes up. The other tests hand a press to the button itself.
    /// </summary>
    [PrebuildSetup(typeof(WeaponSnapshotTests))]
    public sealed class FingerTests : PlayedGame
    {
        private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private Touchscreen _glass;
        private Keyboard _keys;
        private Type _source;
        private bool _lent;
        private object _screens, _always;
        private MethodInfo _hear;
        private InputSettings.BackgroundBehavior _behind;
#if UNITY_EDITOR
        private InputSettings.EditorInputBehaviorInPlayMode _editor;
#endif
        private int _fingers, _downs;

        /// <summary>
        /// In the built game the screens hear of fingers from the input package. In the editor that waits for a window in
        /// front, and for a project that is set to the package.
        /// </summary>
        protected override IEnumerator Before()
        {
            var settings = InputSystem.settings;
            _behind = settings.backgroundBehavior;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
            _editor = settings.editorInputBehaviorInPlayMode;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
            _glass = InputSystem.AddDevice<Touchscreen>();
            _keys = InputSystem.AddDevice<Keyboard>();
            _source = Type.GetType("UnityEngine.InputForUI.EventProvider, UnityEngine.InputForUIModule", true);
            var package = Type.GetType("UnityEngine.InputSystem.Plugins.InputForUI.InputSystemProvider, Unity.InputSystem.ForUI", true);
            object now = _source.GetProperty("provider", Any).GetValue(null);
            _lent = !package.IsInstanceOfType(now);
            if (_lent) _source.GetMethod("SetMockProvider", Any).Invoke(null, new[] { Activator.CreateInstance(package, true) });
            Debug.Log($"[finger] the screens listen to {now?.GetType().Name}{(_lent ? ", now to the package" : "")}; in front: {Application.isFocused}");
            var toolkit = typeof(VisualElement).Assembly;
            _screens = toolkit.GetType("UnityEngine.UIElements.UIElementsRuntimeUtility", true).GetProperty("defaultEventSystem", Any).GetValue(null);
            _hear = _screens.GetType().GetMethod("Update", Any);
            _always = Enum.Parse(_hear.GetParameters()[0].ParameterType, "Always");
            yield break;
        }

        protected override IEnumerator After()
        {
            if (_lent) _source.GetMethod("ClearMockProvider", Any).Invoke(null, null);
            _lent = false;
            if (_glass != null) InputSystem.RemoveDevice(_glass);
            _glass = null;
            if (_keys != null) InputSystem.RemoveDevice(_keys);
            _keys = null;
            InputSystem.settings.backgroundBehavior = _behind;
#if UNITY_EDITOR
            InputSystem.settings.editorInputBehaviorInPlayMode = _editor;
#endif
            yield break;
        }

        // ------------------------------------------------------------------ the finger

        private void Say(int finger, TouchPhase phase, Vector2 at, IPanel panel)
        {
            Vector2 scale = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(1000f, 1000f)) / 1000f;
            var place = new Vector2(at.x / scale.x, Screen.height - at.y / scale.y);
            InputSystem.QueueStateEvent(_glass, new TouchState { touchId = finger, phase = phase, position = place, pressure = 1f });
        }

        /// <summary>A frame, and the screens have heard of all that was said.</summary>
        private IEnumerator Frame()
        {
            InputSystem.Update();
            yield return null;
            _hear.Invoke(_screens, new[] { _always });
        }

        /// <summary>A finger on the middle of it, which moves by <paramref name="step"/> in each of a few frames.</summary>
        private IEnumerator Touch(VisualElement on, string what, Vector2 step, int frames = 4)
        {
            yield return Wait(0.7f); // the screens take no press while they change
            _downs = 0;
            EventCallback<PointerDownEvent> count = _ => _downs++;
            on.RegisterCallback(count, TrickleDown.TrickleDown);
            var panel = on.panel;
            var at = on.worldBound.center;
            int finger = ++_fingers;
            Say(finger, TouchPhase.Began, at, panel);
            yield return Frame();
            for (int i = 1; i <= frames; i++)
            {
                Say(finger, TouchPhase.Moved, at + i * step, panel);
                yield return Frame();
            }
            Say(finger, TouchPhase.Ended, at + frames * step, panel);
            yield return Frame();
            on.UnregisterCallback(count, TrickleDown.TrickleDown);
            Debug.Log($"[finger] {what}: heard of one finger coming down {_downs} times");
            Assert.Greater(_downs, 0, "no finger reaches " + what);
            for (int i = 0; i < 3; i++) yield return Frame();
        }

        private static readonly Vector2 ALittle = new Vector2(1.5f, 1f);

        /// <summary>The phone's back button: the engine passes it on as Escape.</summary>
        private IEnumerator BackButton()
        {
            InputSystem.QueueStateEvent(_keys, new KeyboardState(Key.Escape));
            for (int i = 0; i < 3; i++) yield return null;
            InputSystem.QueueStateEvent(_keys, new KeyboardState());
            for (int i = 0; i < 3; i++) yield return null;
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

        /// <summary>For some seconds: nobody gets nearer to the walls than the picture on them bears.</summary>
        private IEnumerator OffTheWalls(float seconds)
        {
            for (double end = Time.realtimeSinceStartupAsDouble + seconds; Time.realtimeSinceStartupAsDouble < end; )
            {
                yield return null;
                Vector3 at = Eye.localPosition;
                Assert.Less((PhotoRoom.Within(at) - at).magnitude, 0.001f, "the player walks into a wall, to " + at.ToString("F2"));
            }
        }

        // ------------------------------------------------------------------ the tests

        [UnityTest, Timeout(600000)]
        public IEnumerator AFingerInTheMenusPressesOnce()
        {
            yield return Accept(false);
            int steps = 0;
            var plus = new RfIconButton("plus", false, true) { style = { position = Position.Absolute, left = 300f, top = 300f } };
            plus.clicked += () => steps++;
            Menu.Shell.Current.Add(plus);
            yield return Touch(plus, "a stepper", ALittle);
            Assert.AreEqual(1, steps, "one press on a stepper is not one step");

            // A long press beside a sheet closes it, and does nothing more when the finger moves at last.
            var sheet = new VisualElement();
            Menu.Shell.ShowSheet("beside", sheet);
            yield return Wait(0.3f);
            yield return Until(() => !RfMotion.IsInert(sheet), 10f, "a sheet does not come");
            var beside = plus.worldBound.center;
            Say(++_fingers, TouchPhase.Began, beside, plus.panel);
            yield return Frame();
            yield return Until(() => sheet.panel == null, 10f, "a touch beside a sheet does not close it");
            Say(_fingers, TouchPhase.Moved, beside + ALittle, plus.panel);
            yield return Frame();
            Say(_fingers, TouchPhase.Ended, beside + ALittle, plus.panel);
            for (int i = 0; i < 4; i++) yield return Frame();
            Assert.AreEqual(1, steps, "the finger that closed a sheet also presses what lay under it");
            plus.RemoveFromHierarchy();

            yield return Press(Menu.Shell.Current.Q<RfIconButton>(), "the settings button");
            yield return At(RfMenu.Settings);
            var rows = Menu.Shell.Current.Query<RfListRow>().Where(r => r.Q<RfToggle>() != null).ToList();
            var list = rows[0].GetFirstAncestorOfType<ScrollView>();
            var row = rows.Last(r => list.contentViewport.worldBound.Contains(r.worldBound.center));
            bool on = row.Q<RfToggle>().On;
            yield return Touch(row, "a row", ALittle);
            Assert.AreNotEqual(on, row.Q<RfToggle>().On, "a press on a row does not turn its switch once");
            yield return Touch(row, "a row, to move the list", new Vector2(0f, -30f));
            yield return Wait(0.5f);
            Assert.Greater(list.scrollOffset.y, 20f, "the list does not follow the finger");
            Assert.AreNotEqual(on, row.Q<RfToggle>().On, "moving the list turns a switch");
            Assert.IsFalse(row.ClassListContains("rf-is-pressed"), "the row under the finger that moved the list stays lit");
            NoFaults();
        }

        /// <summary>The back button closes the phone's keyboard and nothing else, and a name stays however its screen is left.</summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator BackWhileANameIsTypedStaysOnItsScreen()
        {
            yield return Accept(false);
            yield return Press(Labelled("home.friends"), "PLAY WITH FRIENDS");
            yield return At(RfMenu.Friends);
            var field = Menu.Shell.Current.Q<RfField>();
            bool Typing() => field.focusController.focusedElement is VisualElement on && field.Contains(on);
            yield return Touch(field, "the name", ALittle);
            Assert.IsTrue(Typing(), "a finger on the name does not open its field");
            yield return BackButton();
            Assert.IsFalse(Typing(), "the back button does not end the typing");
            Assert.AreEqual(RfMenu.Friends, Menu.Current, "the back button that closes the keyboard leaves the screen as well");

            // Heard a moment after the keyboard has gone.
            field.Input.Focus();
            for (int i = 0; i < 3; i++) yield return null;
            Assert.IsTrue(Typing(), "the field does not open again");
            field.Input.Blur();
            yield return BackButton();
            Assert.IsFalse(Typing());
            Assert.AreEqual(RfMenu.Friends, Menu.Current, "the back button is heard once more after the keyboard has gone");

            field.Input.value = "noa";
            yield return Wait(0.7f);
            yield return BackButton();
            yield return At(RfMenu.Home);
            Assert.AreEqual("NOA", Menu.State.PlayerName, "a name that was typed is gone when its screen is left");
            yield return Press(Labelled("home.friends"), "PLAY WITH FRIENDS");
            yield return At(RfMenu.Friends);
            Assert.AreEqual("NOA", Menu.Shell.Current.Q<RfField>().Value, "the field does not show the name that was typed before");
            NoFaults();
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator AFingerInPlayPressesOnce()
        {
            yield return Accept(false);
            yield return Press(Labelled("home.cam"), "CAM MODE");
            yield return InPlay();
            yield return Until(() => !_root.Rehearsal.Running, 30f, "the rehearsal does not end");
            yield return Touch(Named("btn-aim"), "AIM", ALittle);
            Assert.IsTrue(_root.Input.Aiming, "a press on AIM does not aim");
            yield return Touch(Named("btn-aim"), "AIM", ALittle);
            Assert.IsFalse(_root.Input.Aiming, "a second press on AIM does not stop it");
            int films = 0;
            _root.Hud.RecordToggled += () => films++;
            yield return Touch(Named("record"), "the red button", ALittle);
            Assert.AreEqual(1, films, "one press on the red button is not one");

            // A tap that comes and goes within one frame is a shot.
            yield return Wait(0.5f);
            var fire = Named("btn-fire");
            var at = fire.worldBound.center;
            int left = Gun.AmmoInMag;
            Say(++_fingers, TouchPhase.Began, at, fire.panel);
            Say(_fingers, TouchPhase.Ended, at, fire.panel);
            for (int i = 0; i < 4; i++) yield return Frame();
            Assert.AreEqual(left - 1, Gun.AmmoInMag, "a quick tap on FIRE is not one shot");

            // Many touches of two fingers in one slow frame: the screens hear of them in any order.
            int thumb = ++_fingers, other = ++_fingers;
            var free = new Vector2(at.x - 500f, at.y - 300f);
            Say(other, TouchPhase.Began, free, fire.panel);
            for (int i = 0; i < 30; i++)
            {
                if (i == 8 || i == 20) Say(thumb, i == 8 ? TouchPhase.Began : TouchPhase.Ended, at, fire.panel);
                Say(other, TouchPhase.Moved, free + (i + 1) * ALittle, fire.panel);
            }
            Say(other, TouchPhase.Ended, free, fire.panel);
            for (int i = 0; i < 5; i++) yield return Frame();
            Assert.IsFalse(fire.ClassListContains("rf-button--pressed"), "FIRE stays down after the finger is gone");
            Assert.IsFalse(_root.Input.FireHeld, "the weapon goes on firing after the finger is gone");

            yield return Touch(Named("btn-menu"), "MENU", ALittle);
            yield return At(RfMenu.Pause);
            NoFaults();
        }

        /// <summary>
        /// A match ends while a finger fires. FIRE is gone then, and where it was the results have their main button, which
        /// hears of that finger as of a new one when it moves.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator TheFingerThatFiresAsAMatchEndsPressesNothingOnTheResults()
        {
            yield return Accept(false);
            yield return Press(Labelled("home.cam"), "CAM MODE");
            yield return InPlay();
            yield return Until(() => !_root.Rehearsal.Running, 30f, "the rehearsal does not end");
            yield return Wait(0.7f);
            int left = 0, heard = 0;
            Menu.AgainRequested += () => left++;
            var fire = Named("btn-fire");
            var at = fire.worldBound.center;
            var panel = fire.panel;
            int finger = ++_fingers;
            Say(finger, TouchPhase.Began, at, panel);
            for (int i = 0; i < 2; i++) yield return Frame(); // the weapon asks for it in the next one
            Assert.IsTrue(_root.Input.FireHeld, "a finger on FIRE does not fire");
            _root.Hud.Show(UiScreen.None); // as a match does when it is over
            Menu.Show(RfMenu.Results);
            for (int i = 0; i < 3; i++) yield return Frame();
            var main = Menu.Shell.PrimaryButton;
            bool under = main.worldBound.Contains(at);
            if (!under) at = main.worldBound.center; // on this screen's shape the two lie apart
            EventCallback<PointerDownEvent> count = e => { if (e.target is VisualElement on && (on == main || main.Contains(on))) heard++; };
            panel.visualTree.RegisterCallback(count, TrickleDown.TrickleDown);
            for (int i = 1; i <= 4; i++)
            {
                Say(finger, TouchPhase.Moved, at + i * ALittle, panel);
                yield return Frame();
            }
            for (double end = Time.realtimeSinceStartupAsDouble + 1.2; Time.realtimeSinceStartupAsDouble < end; ) yield return Frame();
            Say(finger, TouchPhase.Ended, at + 4 * ALittle, panel);
            for (int i = 0; i < 4; i++) yield return Frame();
            panel.visualTree.UnregisterCallback(count, TrickleDown.TrickleDown);
            Debug.Log($"[finger] the results' main button hears of the finger that fired {heard} times; FIRE lay on it: {under}");
            Assert.AreEqual(0, left, "the finger that fired leaves the results");
            Assert.AreEqual(RfMenu.Results, Menu.Current);
            yield return Until(() => !Menu.Shell.IsBusy, 10f, "the results take no press");
            yield return Touch(main, "BACK TO THE ROOM", ALittle);
            Assert.AreEqual(1, left, "the results can not be left");
            NoFaults();
        }

        /// <summary>One thumb holds FIRE, and rolls on it, while the other one aims, stops aiming and reloads.</summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator TwoFingersPlayTogether()
        {
            yield return Accept(false);
            yield return Press(Labelled("home.cam"), "CAM MODE");
            yield return InPlay();
            yield return Until(() => !_root.Rehearsal.Running, 30f, "the rehearsal does not end");
            yield return Wait(0.7f);
            var fire = Named("btn-fire");
            var at = fire.worldBound.center;
            int full = Gun.AmmoInMag, thumb = ++_fingers;
            Say(thumb, TouchPhase.Began, at, fire.panel);
            yield return Frame();
            foreach (string button in new[] { "btn-aim", "btn-aim", "btn-reload", "btn-fire" })
            {
                var other = Named(button);
                var there = other.worldBound.center - (other == fire ? 20f * ALittle : Vector2.zero);
                bool aimed = _root.Input.Aiming;
                int finger = ++_fingers;
                Say(finger, TouchPhase.Began, there, fire.panel);
                for (int i = 1; i <= 6; i++)
                {
                    if (i < 6) Say(finger, TouchPhase.Moved, there + i * ALittle, fire.panel);
                    else Say(finger, TouchPhase.Ended, there + 5 * ALittle, fire.panel);
                    Say(thumb, TouchPhase.Moved, at + i % 3 * ALittle, fire.panel);
                    yield return Frame();
                    // Whose finger holds it when two are on FIRE is not told; the last one to come is taken.
                    if (other != fire) Assert.IsTrue(_root.Input.FireHeld, "FIRE lets go of its finger when another one touches " + button);
                }
                for (int i = 0; i < 3; i++) yield return Frame();
                if (button == "btn-aim") Assert.AreNotEqual(aimed, _root.Input.Aiming, "AIM does not turn once while FIRE is held");
                if (button == "btn-reload") Assert.IsTrue(Gun.IsReloading, "RELOAD does nothing while FIRE is held");
                if (other != fire) Assert.IsFalse(other.ClassListContains("rf-button--pressed"), button + " stays down after its finger is gone");
                Debug.Log($"[finger] {button} with FIRE held: aiming {_root.Input.Aiming}, reloading {Gun.IsReloading}, {Gun.AmmoInMag} of {full} rounds");
            }
            Say(thumb, TouchPhase.Ended, at, fire.panel);
            for (int i = 0; i < 5; i++) yield return Frame();
            Assert.IsFalse(_root.Input.FireHeld, "the weapon goes on firing after both fingers are gone");
            Assert.IsFalse(fire.ClassListContains("rf-button--pressed"), "FIRE stays down after both fingers are gone");
            NoFaults();
        }

        /// <summary>
        /// Where there is no camera, in the photographed room, the left thumb walks while the right
        /// one turns the player and fires. The walls stop the player, and so does whatever opens over the play screen.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator TheLeftThumbWalksWhileTheRightOneTurnsAndFires()
        {
            Photographed();
            Assert.AreEqual(new Vector3(0f, PhotoRoom.LensHeight, 0f), PhotoRoom.Within(new Vector3(0f, PhotoRoom.LensHeight, 0f)), "nobody can stand where the lens stood");
            yield return Accept(false);
            var look = _root.Rig.Look;
            look.enabled = true;
            _root.Hud.MoveByFinger(look.Turn); // GameRoot does so in a browser
            yield return Press(Labelled("home.cam"), "CAM MODE");
            yield return InPlay();
            yield return Until(() => !_root.Rehearsal.Running, 30f, "the rehearsal does not end");
            yield return Wait(0.7f);
            var stick = Named("stick");
            var fire = Named("btn-fire");
            var glass = fire.panel;
            Assert.IsFalse(Shown(stick), "the move stick is there before anybody touched the screen");
            yield return Touch(Named("btn-aim"), "AIM", ALittle);
            yield return Touch(Named("btn-aim"), "AIM", ALittle);
            Assert.IsTrue(Shown(stick), "a finger does not bring the move stick");
            Vector2 corner = stick.worldBound.center;
            yield return Wait(0.5f);
            Picture("browser_1_play.png");

            // The left thumb: the ring comes under it, and the player goes the way they look.
            Rect all = Named("hud").worldBound;
            var under = new Vector2(all.width * 0.22f, all.height * 0.6f);
            Vector3 from = Eye.position;
            float yaw = Eye.eulerAngles.y;
            int left = ++_fingers;
            Say(left, TouchPhase.Began, under, glass);
            yield return Frame();
            for (int i = 1; i <= 4; i++)
            {
                Say(left, TouchPhase.Moved, under + new Vector2(0f, -25f * i), glass);
                yield return Frame();
            }
            Assert.Less(Vector2.Distance(under, stick.worldBound.center), 2f, "the ring does not come under the thumb");
            yield return Until(() => Flat(Eye.position - from).magnitude > 0.5f, 20f, "the left thumb does not walk");
            Assert.Less(Vector3.Angle(Flat(Eye.position - from), Flat(Eye.forward)), 2f, "the player does not go the way they look");
            Assert.Less(Mathf.Abs(Mathf.DeltaAngle(yaw, Eye.eulerAngles.y)), 0.1f, "the thumb that walks turns the player as well");

            // The right one meanwhile: over an empty part of the screen, and on FIRE.
            foreach (var on in new[] { new Vector2(all.width * 0.55f, all.height * 0.4f), fire.worldBound.center })
            {
                yaw = Eye.eulerAngles.y;
                int right = ++_fingers;
                Say(right, TouchPhase.Began, on, glass);
                yield return Frame();
                for (int i = 1; i <= 8; i++)
                {
                    Say(right, TouchPhase.Moved, on + new Vector2(-20f * i, 0f), glass);
                    Say(left, TouchPhase.Moved, under + new Vector2(i % 2, -140f), glass); // drawn along by now: further than the stick reaches
                    yield return Frame();
                }
                Assert.AreEqual(1f, _root.Hud.TakeWalk().y, 0.02f, "the left thumb does not walk any more while the right one is on the screen");
                Assert.AreEqual(on == fire.worldBound.center, _root.Input.FireHeld, "FIRE and the finger beside it");
                Picture(on == fire.worldBound.center ? "browser_2_walk_and_fire.png" : "browser_2_walk_and_turn.png");
                Say(right, TouchPhase.Ended, on + new Vector2(-160f, 0f), glass);
                for (int i = 0; i < 3; i++) yield return Frame();
                Assert.AreEqual(-160f * 0.11f, Mathf.DeltaAngle(yaw, Eye.eulerAngles.y), 0.5f, "the right finger does not turn the player");
            }
            Assert.IsFalse(_root.Input.FireHeld, "FIRE stays down");
            Assert.Less(Vector2.Distance(under + new Vector2(0f, -28f), stick.worldBound.center), 3f, "the ring is not drawn along by the thumb");

            // The thumb that pressed AIM goes on turning; a finger turns less over the sights, which come up meanwhile.
            var aim = Named("btn-aim");
            Vector2 on2 = aim.worldBound.center;
            bool aimed = _root.Input.Aiming;
            yaw = Eye.eulerAngles.y;
            int thumb = ++_fingers;
            Say(thumb, TouchPhase.Began, on2, glass);
            yield return Frame();
            for (int i = 1; i <= 8; i++)
            {
                Say(thumb, TouchPhase.Moved, on2 + new Vector2(-20f * i, 0f), glass);
                yield return Frame();
            }
            Say(thumb, TouchPhase.Ended, on2 + new Vector2(-160f, 0f), glass);
            for (int i = 0; i < 3; i++) yield return Frame();
            Assert.AreNotEqual(aimed, _root.Input.Aiming, "AIM does not hear a thumb that goes on turning, or hears it twice");
            Assert.That(Mathf.DeltaAngle(Eye.eulerAngles.y, yaw), Is.InRange(13.5f, 18f), "the thumb that pressed AIM does not turn the player");
            Assert.IsFalse(aim.ClassListContains("rf-button--pressed"), "AIM stays down after its thumb is gone");
            Assert.AreEqual(1f, _root.Hud.TakeWalk().y, 0.02f, "the left thumb does not walk any more after AIM");
            yield return Touch(aim, "AIM", ALittle);
            Assert.AreEqual(aimed, _root.Input.Aiming, "AIM does not answer the next touch");

            // Everywhere: ahead, to the right, back and to the left, longer than the room is wide.
            foreach (var way in new[] { Vector2.down, Vector2.right, Vector2.up, Vector2.left })
            {
                Say(left, TouchPhase.Ended, under, glass);
                yield return Frame();
                left = ++_fingers;
                Say(left, TouchPhase.Began, under, glass);
                yield return Frame();
                Say(left, TouchPhase.Moved, under + way * 330f, glass);
                yield return Frame();
                Assert.AreEqual(1f, Vector2.Dot(_root.Hud.TakeWalk(), new Vector2(way.x, -way.y)), 0.02f, "the stick stands " + _root.Hud.TakeWalk());
                yield return OffTheWalls(2.5f);
            }

            // A sheet opens with the thumb on the glass, and closes: the player stands until the thumb comes anew.
            yield return Touch(Named("btn-menu"), "MENU", ALittle);
            yield return At(RfMenu.Pause);
            yield return Wait(0.5f);
            from = Eye.position;
            InputSystem.QueueStateEvent(_keys, new KeyboardState(Key.S));
            yield return Wait(0.5f);
            Assert.AreEqual(0f, (Eye.position - from).magnitude, 1e-4f, "the player walks behind the pause sheet");
            InputSystem.QueueStateEvent(_keys, new KeyboardState());
            yield return Wait(0.2f);
            yield return Press(Menu.Shell.PrimaryButton, "RESUME");
            yield return InPlay();
            yield return Wait(0.7f);
            Assert.AreEqual(0f, (Eye.position - from).magnitude, 1e-4f, "the player walks on after the pause by itself");
            Say(left, TouchPhase.Ended, under, glass);
            for (int i = 0; i < 3; i++) yield return Frame();
            Assert.Less(Vector2.Distance(corner, stick.worldBound.center), 1f, "the stick does not go back to its corner");

            // The keys of a computer: the arrows like W, A, S and D.
            foreach (var key in new[] { Key.W, Key.DownArrow })
            {
                from = Eye.position;
                InputSystem.QueueStateEvent(_keys, new KeyboardState(key));
                yield return Until(() => Flat(Eye.position - from).magnitude > 0.2f, 10f, key + " does not walk");
                InputSystem.QueueStateEvent(_keys, new KeyboardState());
                yield return Wait(0.5f);
                Assert.Greater(Vector3.Dot(Eye.position - from, key == Key.W ? Eye.forward : -Eye.forward), 0f, key + " walks the wrong way");
            }

            // The wall's end beside the stairs stands upright, seen from across the room and from the hall's side.
            var room = Quaternion.Euler(0f, 205f - 268f, 0f);
            for (int i = 0; i < 2; i++)
            {
                Eye.localPosition = room * (i == 0 ? new Vector3(1.8f, PhotoRoom.LensHeight, 0f) : new Vector3(-1.6f, PhotoRoom.LensHeight, 1.2f));
                look.Turn(new Vector2(Mathf.DeltaAngle(Eye.eulerAngles.y, room.eulerAngles.y + (i == 0 ? 255f : 190f)) / 0.11f, 0f));
                yield return OffTheWalls(0.5f);
                Picture(i == 0 ? "browser_3_wall_end_right.png" : "browser_3_wall_end_left.png");
            }

            // The next time everybody starts in the middle again.
            yield return LeaveByMenu();
            yield return At(RfMenu.Home);
            yield return Press(Labelled("home.cam"), "CAM MODE");
            yield return InPlay();
            Assert.Less(Vector3.Distance(Eye.localPosition, new Vector3(0f, PhotoRoom.LensHeight, 0f)), 0.001f, "it begins where the last one ended");
            NoFaults();
        }
    }
}
