using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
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
    }
}
