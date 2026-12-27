using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using Roomfire.CameraRig;
using Roomfire.Core;
using Roomfire.Enemies;
using Roomfire.Multiplayer;
using Roomfire.Tests.UiV2;
using Roomfire.UI;
using Roomfire.UI.V2;
using Roomfire.Weapons;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Roomfire.Tests.Art
{
    /// <summary>
    /// The whole game, started as a phone starts it, with the hands that press the buttons on its screens and the eyes
    /// that read them. What is played is in the tests that come from this.
    /// </summary>
    public abstract class PlayedGame
    {
        private const int PhoneWidth = 1560, PhoneHeight = 720; // the shape of a 2340 x 1080 phone
        protected const float Eyes = RoomScanner.AssumedEyeHeight;

        protected GameRoot _root;
        protected RenderTexture _large, _small, _ui;
        protected readonly List<string> _wasteful = new List<string>(); // told at the end, so the rest is still played
        protected Friend _friend;
        private PanelSettings _panel;
        private RenderTexture _panelTarget;
        private bool _panelClears;
        private Color _panelColour;
        private float[] _hips;
        private RenderPipelineAsset _was, _wasQuality;
        private IUiSound _sound;
        private IUiHaptics _haptics;
        private Func<double> _hostNow;
        private Texture2D _photo;
        private int _faults, _failed;

        protected RfMenu Menu => _root.Hud.MenuView.Menu;
        protected WeaponController Gun => _root.Weapon.Controller;
        protected Transform Eye => _root.Rig.WorldCamera.transform;

        /// <summary>The screen: a phone's, until <see cref="Shape"/> changes it.</summary>
        protected int Width { get; private set; }
        protected int Height { get; private set; }

        /// <summary>Between the pictures that are looked at, the room is drawn this many times smaller.</summary>
        protected virtual int Coarse => 20;
        /// <summary>What has to be there before the game starts.</summary>
        protected virtual IEnumerator Before() { yield break; }
        /// <summary>The game is still there, and about to go.</summary>
        protected virtual void Ending() { }
        /// <summary>The game is gone.</summary>
        protected virtual IEnumerator After() { yield break; }
        /// <summary>What else there is to say when something does not come.</summary>
        protected virtual string Findings() => "";

        // ------------------------------------------------------------------ a friend

        /// <summary>A second phone: no screens, only what plays (as in PhonesTogetherTests).</summary>
        protected sealed class Friend
        {
            public GameObject Root;
            public Camera Eye;
            public WeaponController Weapon;
            public NetSession Session;
            public NetMatch Match;
            public string Ended;
            public readonly PlayerInputState Input = new PlayerInputState();

            public static Friend At(Vector3 place, Vector3 towards)
            {
                var f = new Friend { Root = new GameObject("Friend"), Eye = new GameObject("Eye").AddComponent<Camera>() };
                f.Eye.enabled = false;
                f.Eye.transform.SetParent(f.Root.transform, false);
                f.Eye.transform.SetPositionAndRotation(place, Quaternion.LookRotation(towards - place));
                f.Weapon = f.Root.AddComponent<WeaponController>();
                f.Weapon.Init(f.Eye, f.Input, WeaponDefinition.CreateRuntimeDefault(WeaponCatalog.CorvinRifle));
                f.Weapon.InfiniteReserve = false;
                f.Weapon.CatalogStats = true;
                f.Session = f.Root.AddComponent<NetSession>();
                f.Session.Ended += why => f.Ended = why;
                return f;
            }

            /// <summary>Into the match of the room this phone has opened or joined.</summary>
            public void Enter() => Match = NetMatch.Create(Root.transform, Session, Eye, Weapon);

            /// <summary>Joins a room that was opened on this machine.</summary>
            public void Join(NetSession host, string name)
            {
                Session.Joined += Enter;
                var info = host.HostInfo;
                info.Ip = "127.0.0.1";
                Assert.IsTrue(Session.Connect(info, name, PlayerFlags.None), "no attempt was made to join");
            }

            public void Leave()
            {
                if (Match != null) Object.Destroy(Match.gameObject);
                Match = null;
                Session.Leave();
            }
        }

        protected static Vector3 Chest(Vector3 eyes) => eyes + new Vector3(0f, -0.35f, 0f);

        /// <summary>Someone to see, who stands at <paramref name="feet"/>.</summary>
        protected static void Figure(Transform parent, Vector3 feet)
        {
            var look = RuntimeMaterials.Lit("Friend", new Color(0.42f, 0.44f, 0.47f), 0f, 0.2f);
            for (int i = 0; i < 2; i++)
            {
                var go = GameObject.CreatePrimitive(i == 0 ? PrimitiveType.Capsule : PrimitiveType.Sphere);
                Object.DestroyImmediate(go.GetComponent<Collider>());
                go.transform.SetParent(parent, false);
                go.transform.position = new Vector3(feet.x, i == 0 ? 0.72f : 1.58f, feet.z);
                go.transform.localScale = i == 0 ? new Vector3(0.46f, 0.72f, 0.3f) : new Vector3(0.2f, 0.25f, 0.22f);
                go.GetComponent<MeshRenderer>().sharedMaterial = look;
            }
        }

        // ------------------------------------------------------------------ start and end

        [UnitySetUp]
        public IEnumerator Boot()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Inconclusive("no graphics device");
#if UNITY_EDITOR
            UnityEditor.ShaderUtil.allowAsyncCompilation = false; // or the first pictures are cyan
            _was = GraphicsSettings.defaultRenderPipeline;
            _wasQuality = QualitySettings.renderPipeline;
            var pipeline = UnityEditor.AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>("Assets/Roomfire/Settings/RoomfireURP.asset");
            Assert.IsNotNull(pipeline, "the project setup made no render pipeline");
            GraphicsSettings.defaultRenderPipeline = pipeline;
            QualitySettings.renderPipeline = pipeline;
#endif
            PlayerPrefs.DeleteAll(); // a phone that never had the game
            _sound = UiFeedback.Sound;
            _haptics = UiFeedback.Haptics;
            _hostNow = UiFeedback.HostNow;
            yield return null;

            var config = GameConfig.Instance;
            _panel = config.PanelSettings;
            _panelTarget = _panel.targetTexture;
            _panelClears = _panel.clearColor;
            _panelColour = _panel.colorClearValue;
            _panel.clearColor = true;
            _panel.colorClearValue = Color.clear;
            _hips = Array.ConvertAll(config.Weapons, w => w.HipPosition.x);
            Shape(PhoneWidth, PhoneHeight);

            int failed = BootDiagnostics.Report.FailedStages;
            _faults = BootDiagnostics.Report.FrameFaults;
            _wasteful.Clear();
            _failed = 0;
            yield return Before();
            _root = new GameObject("ROOMFIRE").AddComponent<GameRoot>();
            Assert.AreSame(_root, GameRoot.Instance, "another game is still there");
            Assert.AreEqual(failed, BootDiagnostics.Report.FailedStages, "a part of the game did not start: " + BootDiagnostics.Report.FirstError);
            foreach (var look in Eye.GetComponents<EditorLookCamera>()) look.enabled = false;
            Eye.SetPositionAndRotation(new Vector3(0f, Eyes, 0f), Quaternion.identity);
            _root.Rig.WorldCamera.fieldOfView = 46f;
            LookThrough();
            yield return At(RfMenu.Safety);
        }

        /// <summary>From here on the screen has this size: the room's picture, the menus, and where the weapon is held in it.</summary>
        protected void Shape(int wide, int high)
        {
            var old = new[] { _large, _small, _ui };
            Width = wide;
            Height = high;
            _large = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { antiAliasing = 4 };
            _small = new RenderTexture(Width / Coarse, Height / Coarse, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            _ui = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            _panel.targetTexture = _ui;
            // The hip pose follows the window's shape, and only a phone's window has the shape of its screen.
            float share = ViewModelMotion.HipForAspect(Vector3.one, (float)Width / Height).x / ViewModelMotion.HipForAspect(Vector3.one, (float)Screen.width / Screen.height).x;
            var weapons = GameConfig.Instance.Weapons;
            for (int i = 0; i < weapons.Length; i++) weapons[i].HipPosition.x = _hips[i] * share;
            if (_root != null) LookThrough();
            foreach (var rt in old) if (rt != null) Object.Destroy(rt);
        }

        /// <summary>The two cameras look through that screen.</summary>
        private void LookThrough()
        {
            _root.Rig.WorldCamera.targetTexture = _small;
            _root.Rig.ViewModelCamera.aspect = (float)Width / Height;
        }

        [UnityTearDown]
        public IEnumerator Close()
        {
            Time.captureDeltaTime = 0f;
            Time.timeScale = 1f;
            Ending();
            if (_friend != null) Object.Destroy(_friend.Root);
            _friend = null;
            if (_root != null) Object.Destroy(_root.gameObject);
            _root = null;
            SharedOrigin.Reset();
            ColorScheme.Viewer = Team.None;
            if (_sound != null) UiFeedback.Sound = _sound;
            if (_haptics != null) UiFeedback.Haptics = _haptics;
            if (_hostNow != null) UiFeedback.HostNow = _hostNow;
            for (int i = 0; i < 5; i++) yield return null; // Netcode closes at the end of a frame
            yield return After();
            Photograph(null);
            Application.targetFrameRate = -1;
            PlayerPrefs.DeleteAll();
            if (_panel != null)
            {
                _panel.targetTexture = _panelTarget;
                _panel.clearColor = _panelClears;
                _panel.colorClearValue = _panelColour;
                _panel = null;
            }
            var weapons = GameConfig.Instance.Weapons;
            for (int i = 0; _hips != null && i < _hips.Length; i++) weapons[i].HipPosition.x = _hips[i];
            _hips = null;
            foreach (var rt in new[] { _large, _small, _ui }) if (rt != null) Object.Destroy(rt);
#if UNITY_EDITOR
            GraphicsSettings.defaultRenderPipeline = _was;
            QualitySettings.renderPipeline = _wasQuality;
#endif
        }

        /// <summary>From here on there is the photographed room, which the builds carry and the project does not (CiBuild.Room).</summary>
        protected void Photographed()
        {
            var picture = new Texture2D(2, 2, TextureFormat.RGB24, false);
            Assert.IsTrue(picture.LoadImage(File.ReadAllBytes(Path.Combine(Application.dataPath, "../tools/web/room.jpg")), true), "the room's picture is not there");
            Photograph(picture);
        }

        private void Photograph(Texture2D picture)
        {
            const BindingFlags kept = BindingFlags.Static | BindingFlags.NonPublic;
            typeof(PhotoRoom).GetField("_picture", kept).SetValue(null, picture);
            typeof(PhotoRoom).GetField("_asked", kept).SetValue(null, picture != null);
            if (_photo != null) Object.Destroy(_photo);
            _photo = picture;
        }

        // ------------------------------------------------------------------ the player's hands

        /// <summary>The notice, which asks whether matches are recorded and does not go before it is told.</summary>
        protected IEnumerator Accept(bool record)
        {
            yield return Press(Menu.Shell.Current.Query(className: "rf-seg__item").AtIndex(record ? 0 : 1), "the answer about recording");
            yield return Press(Menu.Shell.PrimaryButton, "the notice's button");
            yield return At(RfMenu.Home);
        }

        protected IEnumerator LeaveByMenu()
        {
            yield return Press(Named("btn-menu"), "MENU");
            yield return At(RfMenu.Pause);
            yield return Press(Labelled("pause.leave"), "LEAVE");
            yield return Confirm();
        }

        /// <summary>Yes to the question whether to leave.</summary>
        protected IEnumerator Confirm()
        {
            yield return Until(() => Menu.Shell.Overlays.Q<RfDialog>() != null, 5f, "it goes without asking");
            yield return Press(Menu.Shell.Overlays.Query<RfButton>().Last(), "yes, leave");
        }

        /// <summary>A finger on its middle: it has to be on the screen and under nothing else.</summary>
        protected IEnumerator Press(VisualElement e, string what)
        {
            if (e == null) Fail(what + " is not there");
            var list = e.GetFirstAncestorOfType<ScrollView>();
            if (list != null) list.ScrollTo(e);
            yield return Wait(0.7f); // the screens take no press while they change
            if (!Shown(e) || !e.panel.visualTree.worldBound.Contains(e.worldBound.center))
                Fail(what + " is not on the screen: " + e.worldBound + " of " + e.panel.visualTree.worldBound);
            var under = e.panel.Pick(e.worldBound.center);
            if (under == null || under != e && !e.Contains(under))
                Fail(what + " cannot be pressed, over it is " + (under == null ? "nothing" : under.name + " ." + string.Join(".", under.GetClasses())));
            UiV2ShellTests.Tap(e);
            yield return null;
        }

        /// <summary>The phone's back button or gesture. The menus take none while they change.</summary>
        protected IEnumerator Back()
        {
            yield return Wait(0.7f);
            Menu.Shell.Back();
            yield return null;
        }

        protected void Hold(bool fire) => UiV2ShellTests.Send(Named("btn-fire"), fire ? EventType.MouseDown : EventType.MouseUp);

        /// <summary>The rules of the run that is played: a test that takes its time gives its player their health back.</summary>
        protected PveRun RunRules => (PveRun)typeof(PveDirector).GetField("_run", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(_root.Pve);

        protected Enemy Nearest()
        {
            Enemy best = null;
            foreach (var e in _root.Pve.GetComponentsInChildren<Enemy>())
                if (e.IsAlive && (best == null || (e.transform.position - Eye.position).sqrMagnitude < (best.transform.position - Eye.position).sqrMagnitude)) best = e;
            return best;
        }

        // ------------------------------------------------------------------ the player's eyes

        protected VisualElement Named(string name)
        {
            var e = _root.Hud.Root.panel.visualTree.Q(name);
            Assert.IsNotNull(e, "the screens have no " + name);
            return e;
        }

        protected string Text(string label) => ((Label)Named(label)).text ?? "";

        protected RfButton Labelled(string key)
        {
            string text = RfStrings.Get(key);
            return Menu.Shell.Current.Query<RfButton>().Where(b => b.Text == text).First();
        }

        protected static bool Shown(VisualElement e)
        {
            if (e == null || e.panel == null || e.worldBound.width < 1f || e.worldBound.height < 1f) return false;
            for (var v = e; v != null; v = v.hierarchy.parent)
                if (v.resolvedStyle.display == DisplayStyle.None || v.resolvedStyle.visibility == Visibility.Hidden) return false;
            return true;
        }

        protected IEnumerator At(string screen)
        {
            for (double end = Time.realtimeSinceStartupAsDouble + 15.0; Menu.Current != screen || Menu.Shell.IsBusy; )
            {
                if (Time.realtimeSinceStartupAsDouble > end) Fail("the screen \"" + screen + "\" does not come; there is \"" + Menu.Current + "\"");
                yield return null;
            }
        }

        /// <summary>No menu, the weapon in the hands and its buttons there.</summary>
        protected IEnumerator InPlay() =>
            Until(() => Menu.Current == null && _root.Weapon.gameObject.activeInHierarchy && Shown(Named("btn-fire")), 15f, "the weapon and its buttons do not come");

        protected IEnumerator Until(Func<bool> done, float seconds, string otherwise)
        {
            for (double end = Time.realtimeSinceStartupAsDouble + seconds; !done(); )
            {
                if (Time.realtimeSinceStartupAsDouble > end) Fail(otherwise);
                yield return null;
            }
        }

        protected static IEnumerator Wait(float seconds)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            for (int frames = 0; frames < 5 || Time.realtimeSinceStartupAsDouble < end; frames++) yield return null;
        }

        /// <summary>Says what is wrong, with a picture of it and where the screens lie.</summary>
        protected void Fail(string why)
        {
            var say = new StringBuilder("[screens]");
            foreach (var d in _root.GetComponentsInChildren<UIDocument>(true))
                say.Append(' ').Append(d.name).Append(' ').Append(d.rootVisualElement == null ? "none" : d.rootVisualElement.worldBound.ToString()).Append(';');
            Debug.Log(say.Append(Findings()).ToString());
            var seen = See();
            UiV2SnapshotTests.Print("game_failed_" + TestContext.CurrentContext.Test.Name + (++_failed > 1 ? "_" + _failed : "") + ".png", seen.EncodeToPNG());
            Object.Destroy(seen);
            Assert.Fail(why);
        }

        /// <summary>What does not stop a player and is still wrong.</summary>
        protected void NoFaults()
        {
            Assert.AreEqual(_faults, BootDiagnostics.Report.FrameFaults, "a script was switched off: " + BootDiagnostics.Report.FirstError);
            Assert.IsEmpty(_wasteful, "these take memory frame after frame");
        }

        protected void Picture(string file)
        {
            var seen = See();
            var px = seen.GetPixels32();
            bool blank = true;
            for (int i = 0; i < px.Length && blank; i += 131) blank = Mathf.Abs(px[i].r - px[0].r) < 3 && Mathf.Abs(px[i].g - px[0].g) < 3;
            UiV2SnapshotTests.Print(file, seen.EncodeToPNG());
            Object.Destroy(seen);
            Assert.IsFalse(blank, file + " is one flat colour");
        }

        /// <summary>
        /// The room and the weapon with the screens over them, blended in linear light as on a phone. The screens
        /// draw into a texture of their own, with their colours already multiplied by how much they cover.
        /// </summary>
        protected Texture2D See()
        {
            var eye = _root.Rig.WorldCamera;
            eye.targetTexture = _large;
            eye.Render();
            eye.targetTexture = _small;
            var light = Read(_large, TextureFormat.RGBAHalf, true);
            var room = light.GetPixels();
            Object.Destroy(light);
            var screens = Read(_ui, TextureFormat.RGBA32, false);
            var ui = screens.GetPixels32();
            Object.Destroy(screens);
            var linear = new float[256];
            for (int i = 0; i < 256; i++) linear[i] = Mathf.GammaToLinearSpace(i / 255f);
            for (int i = 0; i < ui.Length; i++)
            {
                float through = 1f - ui[i].a / 255f;
                ui[i] = new Color32(Byte(linear[ui[i].r] + through * Mathf.Clamp01(room[i].r)), Byte(linear[ui[i].g] + through * Mathf.Clamp01(room[i].g)),
                                    Byte(linear[ui[i].b] + through * Mathf.Clamp01(room[i].b)), 255);
            }
            var tex = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            tex.SetPixels32(ui);
            tex.Apply();
            return tex;
        }

        protected static Texture2D Read(RenderTexture from, TextureFormat format, bool linear)
        {
            var tex = new Texture2D(from.width, from.height, format, false, linear);
            var was = RenderTexture.active;
            RenderTexture.active = from;
            tex.ReadPixels(new Rect(0, 0, from.width, from.height), 0, 0);
            RenderTexture.active = was;
            return tex;
        }

        protected static byte Byte(float linear) => (byte)Mathf.RoundToInt(Mathf.LinearToGammaSpace(Mathf.Clamp01(linear)) * 255f);
    }
}
