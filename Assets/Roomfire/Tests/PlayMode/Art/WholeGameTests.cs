using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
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
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
#if UNITY_EDITOR
using UnityEditor.Profiling;
using UnityEditorInternal;
#endif
using Object = UnityEngine.Object;

namespace Roomfire.Tests.Art
{
    /// <summary>
    /// The whole game, started as a phone starts it and played by pressing the buttons on its own screens: the
    /// notice, Cam Mode, a run of Defend the Room, and a match with a friend from the lobby to the results and
    /// back. What the editor has not is left out: a camera, what is read through it, and a clip's file.
    /// It prints what the player sees, the room, the weapon and the screens in one picture, and lists which of
    /// the game's scripts take memory while it is played.
    /// </summary>
    [PrebuildSetup(typeof(WeaponSnapshotTests))]
    public sealed class WholeGameTests
    {
        private const int Width = 1560, Height = 720; // the shape of a 2340 x 1080 phone
        private const float Eyes = RoomScanner.AssumedEyeHeight;
        /// <summary>What a script may take on average, in bytes a frame: the network package makes a 48 byte array for each message sent.</summary>
        private const float Crumbs = 64f;
        private static readonly Vector3 There = new Vector3(0f, Eyes, 2f);

        /// <summary>The second phone: no screens, only what plays (as in PhonesTogetherTests).</summary>
        private sealed class Friend
        {
            public GameObject Root;
            public NetSession Session;
            public NetMatch Match;
            public string Ended;
            public readonly PlayerInputState Input = new PlayerInputState();

            public void Leave()
            {
                if (Match != null) Object.Destroy(Match.gameObject);
                Match = null;
                Session.Leave();
            }
        }

        private GameRoot _root;
        private Friend _friend;
        private PanelSettings _panel;
        private RenderTexture _large, _small, _ui, _panelTarget;
        private bool _panelClears;
        private Color _panelColour;
        private float[] _hips;
        private RenderPipelineAsset _was, _wasQuality;
        private IUiSound _sound;
        private IUiHaptics _haptics;
        private Func<double> _hostNow;
        private int _faults;
        private readonly List<string> _wasteful = new List<string>(); // told at the end, so the rest is still played

        private RfMenu Menu => _root.Hud.MenuView.Menu;
        private WeaponController Gun => _root.Weapon.Controller;
        private Transform Eye => _root.Rig.WorldCamera.transform;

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

            _large = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { antiAliasing = 4 };
            _small = new RenderTexture(Width / 20, Height / 20, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            _ui = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var config = GameConfig.Instance;
            _panel = config.PanelSettings;
            _panelTarget = _panel.targetTexture;
            _panelClears = _panel.clearColor;
            _panelColour = _panel.colorClearValue;
            _panel.targetTexture = _ui;
            _panel.clearColor = true;
            _panel.colorClearValue = Color.clear;
            // The hip pose follows the window's shape, and only a phone's window has the shape of its screen.
            float share = ViewModelMotion.HipForAspect(Vector3.one, (float)Screen.width / Screen.height).x;
            _hips = Array.ConvertAll(config.Weapons, w => w.HipPosition.x);
            foreach (var w in config.Weapons) w.HipPosition.x /= share;

            int failed = BootDiagnostics.Report.FailedStages;
            _faults = BootDiagnostics.Report.FrameFaults;
            _wasteful.Clear();
            _root = new GameObject("ROOMFIRE").AddComponent<GameRoot>();
            Assert.AreSame(_root, GameRoot.Instance, "another game is still there");
            Assert.AreEqual(failed, BootDiagnostics.Report.FailedStages, "a part of the game did not start: " + BootDiagnostics.Report.FirstError);
            foreach (var look in Eye.GetComponents<EditorLookCamera>()) look.enabled = false;
            Eye.SetPositionAndRotation(new Vector3(0f, Eyes, 0f), Quaternion.identity);
            _root.Rig.WorldCamera.fieldOfView = 46f;
            _root.Rig.WorldCamera.targetTexture = _small;
            _root.Rig.ViewModelCamera.aspect = (float)Width / Height;
            yield return At(RfMenu.Safety);
        }

        [UnityTearDown]
        public IEnumerator Close()
        {
            Time.captureDeltaTime = 0f;
            Time.timeScale = 1f;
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

        // ------------------------------------------------------------------ the game

        [UnityTest, Timeout(600000)]
        public IEnumerator CamMode()
        {
            yield return Accept(true);
            yield return Press(Menu.Shell.Current.Q<RfIconButton>(), "the settings button");
            yield return At(RfMenu.Settings);
            yield return Press(Menu.Shell.TopBand.Q<RfIconButton>(), "the way back from the settings");
            yield return At(RfMenu.Home);
            var drawn = Trace();
            yield return Press(Labelled("home.cam"), "CAM MODE");
            yield return InPlay();
            yield return Until(() => !_root.Rehearsal.Running, 30f, "the rehearsal does not end");
            Assert.Greater(_root.Rehearsal.Kinds, 10, "the rehearsal showed next to nothing");
            yield return null;
            Assert.IsNull(Eye.Find("Rehearsal"), "the rehearsal left something behind");
            Assert.IsNull(_root.Rig.ViewModelCamera.transform.Find("Rehearsal"), "the rehearsal left something behind");
            Assert.AreEqual(WeaponCatalog.CorvinRifle, Gun.Definition.Id);
            drawn.EndTrace();
            var play = Trace();

            // As long as the finger stays.
            int full = Gun.AmmoInMag;
            Look(new Vector3(0.4f, 1.25f, 2.45f));
            yield return Wait(0.5f);
            Hold(true);
            yield return Until(() => Gun.AmmoInMag <= full - 4, 10f, "FIRE is held and nothing is fired");
            Picture("game_cam.png");
            Hold(false);
            int left = Gun.AmmoInMag;
            yield return Wait(0.5f);
            Assert.AreEqual(left, Gun.AmmoInMag, "FIRE is let go and it goes on");
            StringAssert.Contains(left.ToString(), Text("ammo-mag"));

            yield return Press(Named("btn-aim"), "AIM");
            yield return Until(() => Gun.IsAiming, 3f, "AIM does nothing");
            yield return Wait(0.6f);
            Picture("game_aim.png");
            _root.Rig.Load.Draw(0.7f, 30); // as on a phone close to overheating
            Picture("game_aim_small.png");
            _root.Rig.Load.Draw(1f, 0);
            First("Cam Mode", drawn, play);
            yield return Press(Named("btn-aim"), "AIM");
            yield return Until(() => !Gun.IsAiming, 3f, "the sights stay up");

            yield return Press(Named("btn-reload"), "RELOAD");
            yield return Until(() => Gun.IsReloading, 3f, "RELOAD does nothing");
            yield return Until(() => !Gun.IsReloading, 10f, "the reload does not end");
            Assert.AreEqual(full, Gun.AmmoInMag);
            yield return Press(Named("btn-reload"), "RELOAD");
            yield return Until(() => _root.Weapon.ViewAnim.Inspecting, 3f, "with a full magazine RELOAD shows the weapon");

            _root.Rig.WorldCamera.targetTexture = _large; // the screen, for a video that can be looked at
            yield return Press(Named("record"), "REC");
            yield return Until(() => _root.Recorder.IsRecording && Named("record").ClassListContains("rf-recording"), 5f, "REC does not start");
            for (int i = 0; i < 3; i++)
            {
                yield return Wait(0.3f);
                // An editor without a window has no end of a frame, for which the recorder waits.
                _root.Rig.WorldCamera.Render();
                _root.Recorder.Capture();
            }
            Filmed("game_clip.png");
            yield return Press(Named("record"), "REC");
            yield return Until(() => !_root.Recorder.IsRecording && Text("toast-text").StartsWith("Clip"), 15f, "the clip does not end");
            _root.Rig.WorldCamera.targetTexture = _small;

            yield return Press(Named("btn-menu"), "MENU");
            yield return At(RfMenu.Pause);
            yield return Press(Menu.Shell.PrimaryButton, "RESUME");
            yield return InPlay();

            // The phone's own back button opens it as well, and closes it.
            yield return Back();
            yield return At(RfMenu.Pause);
            yield return Back();
            yield return InPlay();

            // On a phone where AR does not start: home again, which says so and opens the mode anew. It can take the
            // phone a while to find out, and the player may be on the pause sheet by then.
            yield return Press(Named("btn-menu"), "MENU");
            yield return At(RfMenu.Pause);
            _root.NoRoom();
            yield return At(RfMenu.Home);
            Assert.AreEqual(RfMenu.NoAr, Menu.Shell.Stack.TopOverlay);
            Assert.IsFalse(_root.Weapon.gameObject.activeInHierarchy, "the weapon stays behind the menu");
            yield return Press(Menu.Shell.Root.Q<RfDialog>().Query<RfButton>().Where(b => b.Text == RfStrings.Get("menu.ar.failed_action")).First(), "TRY AGAIN");
            yield return InPlay();
            yield return LeaveByMenu();
            yield return At(RfMenu.Home);

            // Over a menu, it closes what lies on top.
            _root.Share.Open();
            yield return Back();
            Assert.IsFalse(_root.Share.IsOpen, "back does not close the share screen");
            yield return At(RfMenu.Home);
            NoFaults();
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator DefendTheRoom()
        {
            yield return Accept(false);
            yield return Press(Labelled("home.change_weapon"), "CHANGE WEAPON");
            yield return At(RfMenu.Armoury);
            yield return Press(Menu.Shell.Current.Query<RfWeaponCard>().AtIndex(WeaponCatalog.HaldenSmg - 1), "the second weapon");
            yield return Press(Menu.Shell.PrimaryButton, "EQUIP");
            yield return At(RfMenu.Home);
            Assert.AreEqual(WeaponCatalog.HaldenSmg, Menu.State.WeaponId);

            var drawn = Trace();
            yield return Press(Labelled("home.pve"), "DEFEND THE ROOM");
            yield return InPlay();
            yield return Until(() => !_root.Rehearsal.Running, 30f, "the rehearsal does not end");
            drawn.EndTrace();
            var play = Trace();
            Assert.AreEqual(WeaponCatalog.HaldenSmg, Gun.Definition.Id, "not the weapon that was picked");
            yield return Until(() => _root.Pve.IsPlaying, 10f, "the run does not start");

            // They come out of the walls, and fall to the weapon.
            yield return Until(() => Nearest() != null, 30f, "no drone comes");
            Hold(true);
            yield return Watch("defend the room", 150, () => { var e = Nearest(); if (e != null) Look(e.transform.position); });
            int down = 0;
            bool shown = false;
            Enemy target = null;
            for (double end = Time.realtimeSinceStartupAsDouble + 60.0; down < 2; )
            {
                if (Time.realtimeSinceStartupAsDouble > end) Fail("the drones do not fall");
                if (target != null && !target.IsAlive) { down++; target = null; }
                if (target == null) target = Nearest();
                if (target != null)
                {
                    Look(target.transform.position);
                    if (!shown && Vector3.Distance(Eye.position, target.transform.position) < 2.1f)
                    {
                        shown = true;
                        yield return null;
                        Picture("game_defend.png");
                    }
                }
                yield return null;
            }
            Hold(false);
            Assert.AreNotEqual("0", Text("pve-score"));
            First("Defend the Room", drawn, play);

            // The run waits behind the menu.
            yield return Press(Named("btn-menu"), "MENU");
            yield return At(RfMenu.Pause);
            Assert.AreEqual(0f, Time.timeScale, "the run goes on behind the menu");
            yield return Wait(0.5f);
            Picture("game_pause.png");
            yield return Press(Menu.Shell.PrimaryButton, "RESUME");
            yield return InPlay();
            Assert.AreEqual(1f, Time.timeScale, "the run stands still");

            // Whoever stands there and does nothing goes down.
            yield return Until(() => Shown(Named("pve-over")), 150f, "the run does not end");
            Assert.IsFalse(_root.Pve.IsPlaying);
            Assert.IsFalse(Shown(Named("pve-recap")), "a recap of a run that was not recorded");
            int best = int.Parse(Text("pve-over-best"));
            yield return Wait(0.5f);
            Picture("game_over.png");
            yield return Press(Named("pve-again"), "PLAY AGAIN");
            yield return Until(() => _root.Pve.IsPlaying && !Shown(Named("pve-over")), 10f, "there is no second run");
            yield return InPlay();
            yield return LeaveByMenu();
            yield return At(RfMenu.Home);
            Assert.AreEqual(1f, Time.timeScale, "the game stands still after a run");
            Assert.AreEqual(best, Menu.State.BestWave);
            NoFaults();
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator AMatchWithAFriend()
        {
            if (NetSession.LocalLanAddress() == null) Assert.Ignore("this machine has no address in a local network to open a room on");
            yield return Accept(false);
            yield return Press(Labelled("home.friends"), "PLAY WITH FRIENDS");
            yield return At(RfMenu.Friends);
            Menu.Shell.Current.Q<TextField>().value = "DANA";
            yield return Press(Labelled("friends.host"), "HOST");
            yield return At(RfMenu.Lobby);
            var room = _root.Mp.GetComponentInChildren<NetSession>();
            var match = _root.Mp.GetComponentInChildren<NetMatch>();
            _friend = Join(room, "NOAM");
            yield return Until(() => Menu.State.Players.Count == 2, 15f, "the friend is not in the lobby");

            yield return Press(Labelled("lobby.enlarge"), "ENLARGE");
            yield return Until(() => Shown(Named("mp-marker-done")), 5f, "the join code does not show");
            yield return Back();
            yield return At(RfMenu.Lobby);

            // One button leads through it: the code that shares the room, the two bases, the start.
            yield return Press(Menu.Shell.PrimaryButton, "SHOW SYNC CODE");
            yield return Until(() => Shown(Named("mp-marker-done")), 5f, "the sync code does not show");
            yield return Press(Named("mp-marker-done"), "DONE");
            yield return At(RfMenu.Lobby);
            yield return Press(Menu.Shell.PrimaryButton, "PLACE THE BASES");
            yield return At(RfMenu.Bases);
            Eye.rotation = Quaternion.LookRotation(new Vector3(0f, -1f, -1f));
            yield return Press(Menu.Shell.PrimaryButton, "PLACE, for the first base");
            Eye.rotation = Quaternion.LookRotation(new Vector3(0f, -1f, 1f));
            yield return Wait(0.3f);
            Picture("game_bases.png");
            yield return Press(Menu.Shell.PrimaryButton, "PLACE, for the second base");
            yield return At(RfMenu.Lobby);
            Assert.IsTrue(Menu.State.BasesPlaced);
            yield return Press(Menu.Shell.PrimaryButton, "START");
            yield return InPlay();
            Assert.AreEqual(MatchPhase.Running, match.Phase);

            // 3, 2, 1: nothing is fired before GO, however long FIRE is held.
            yield return Until(() => Shown(Named("mp-count")), 5f, "nobody counts down");
            int full = Gun.AmmoInMag;
            Look(new Vector3(1.2f, 1.2f, 2.45f));
            Hold(true);
            for (double end = Time.realtimeSinceStartupAsDouble + 15.0; !match.IsLive; )
            {
                if (Time.realtimeSinceStartupAsDouble > end) Fail("there is no GO");
                Assert.AreEqual(full, Gun.AmmoInMag, "it fires before GO");
                yield return null;
            }
            yield return Watch("a match", 150, null);
            Hold(false);
            Assert.Less(Gun.AmmoInMag, full, "FIRE is held and nothing is fired");

            // The friend is quicker.
            int friend = _friend.Session.LocalPlayerId;
            Look(Chest(There));
            yield return Until(() => !match.Local.Protected && match.Remotes[friend].Tracked, 10f, "the friend is nowhere to be seen");
            _friend.Input.FireHeld = true;
            yield return Until(() => match.Local.Life != LifeState.Alive, 20f, "the friend's shots do nothing");
            _friend.Input.FireHeld = false;
            yield return Until(() => Shown(Named("mp-dead")), 3f, "nothing says what happened");
            StringAssert.Contains("NOAM", Text("mp-dead-by"));
            Assert.IsFalse(Shown(Named("btn-fire")), "FIRE stays for someone who is down");
            yield return Wait(1f);
            Picture("game_down.png");

            // Back to their own base, which is behind them: a mark says so. And still there for a moment.
            yield return Until(() => match.Local.Life == LifeState.WalkingBack, 15f, "the kill-cam does not end");
            var ways = (WayMarks)Named("mp-ways");
            yield return Until(() => ways.Shows, 3f, "nothing says which way their base is");
            yield return Wait(0.5f);
            Picture("game_back.png");
            Vector3 home = SharedOrigin.ToWorld(match.BaseAlpha);
            Eye.position = new Vector3(home.x, Eyes, home.z);
            Look(Chest(There));
            yield return Until(() => match.Local.Life == LifeState.Alive, 20f, "at their own base and not back in");
            yield return InPlay();
            Assert.IsFalse(Shown(Named("mp-dead")));
            yield return Until(() => !ways.Shows, 3f, "the mark stays for somebody who is back in");

            // And now the other way round.
            yield return Until(() => !match.Views[friend].Protected, 10f, "nobody can hurt the friend");
            Hold(true);
            yield return Until(() => match.Views[friend].Health < 100f, 10f, "the shots do nothing to the friend");
            Picture("game_match.png");
            yield return Until(() => match.Views[friend].Deaths == 1, 20f, "the friend does not go down");
            Hold(false);
            yield return Until(() => Text("mp-score-own-value") == "1" && Text("mp-score-other-value") == "1", 5f, "the score does not say so");
            StringAssert.Contains("NOAM", Text("mp-feed-0"));

            // A match cannot wait behind the menu. The friend goes meanwhile, so the results come by themselves.
            yield return Press(Named("btn-menu"), "MENU");
            yield return At(RfMenu.Pause);
            Assert.AreEqual(1f, Time.timeScale, "the match stands still");
            yield return Press(Menu.Shell.PrimaryButton, "RESUME");
            yield return InPlay();
            yield return Press(Named("btn-menu"), "MENU");
            yield return At(RfMenu.Pause);
            _friend.Leave();
            yield return At(RfMenu.Results);
            Assert.IsNotEmpty(Menu.State.ResultTitle);
            Assert.IsFalse(Menu.State.HasRecap, "a recap of a match that was not recorded");
            yield return Wait(1f);
            Picture("game_results.png");
            yield return Press(Menu.Shell.PrimaryButton, "BACK TO THE ROOM");
            yield return At(RfMenu.Lobby);
            Assert.AreEqual(1, Menu.State.Players.Count);
            yield return Press(Menu.Shell.TopBand.Q<RfIconButton>(), "the way out of the lobby");
            yield return Confirm();
            yield return At(RfMenu.Friends);
            Assert.IsFalse(room.IsActive, "the room stays open");
            yield return Press(Menu.Shell.TopBand.Q<RfIconButton>(), "the way back from PLAY WITH FRIENDS");
            yield return At(RfMenu.Home);
            Assert.AreEqual("DANA", Menu.State.PlayerName);
            NoFaults();
        }

        // ------------------------------------------------------------------ the player's hands

        /// <summary>The notice, which asks whether matches are recorded and does not go before it is told.</summary>
        private IEnumerator Accept(bool record)
        {
            yield return Press(Menu.Shell.Current.Query(className: "rf-seg__item").AtIndex(record ? 0 : 1), "the answer about recording");
            yield return Press(Menu.Shell.PrimaryButton, "the notice's button");
            yield return At(RfMenu.Home);
        }

        private IEnumerator LeaveByMenu()
        {
            yield return Press(Named("btn-menu"), "MENU");
            yield return At(RfMenu.Pause);
            yield return Press(Labelled("pause.leave"), "LEAVE");
            yield return Confirm();
        }

        /// <summary>Yes to the question whether to leave.</summary>
        private IEnumerator Confirm()
        {
            yield return Until(() => Menu.Shell.Overlays.Q<RfDialog>() != null, 5f, "it goes without asking");
            yield return Press(Menu.Shell.Overlays.Query<RfButton>().Last(), "yes, leave");
        }

        /// <summary>A finger on its middle: it has to be on the screen and under nothing else.</summary>
        private IEnumerator Press(VisualElement e, string what)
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
        private IEnumerator Back()
        {
            yield return Wait(0.7f);
            Menu.Shell.Back();
            yield return null;
        }

        private void Hold(bool fire) => UiV2ShellTests.Send(Named("btn-fire"), fire ? EventType.MouseDown : EventType.MouseUp);

        private void Look(Vector3 at) => Eye.rotation = Quaternion.LookRotation(at - Eye.position);

        private static Vector3 Chest(Vector3 eyes) => eyes + new Vector3(0f, -0.35f, 0f);

        private Enemy Nearest()
        {
            Enemy best = null;
            foreach (var e in _root.Pve.GetComponentsInChildren<Enemy>())
                if (e.IsAlive && (best == null || (e.transform.position - Eye.position).sqrMagnitude < (best.transform.position - Eye.position).sqrMagnitude)) best = e;
            return best;
        }

        /// <summary>A friend's phone on the same network, held at <see cref="There"/>; someone to see stands behind it.</summary>
        private static Friend Join(NetSession host, string name)
        {
            var f = new Friend { Root = new GameObject("Friend") };
            var eye = new GameObject("Eye").AddComponent<Camera>();
            eye.enabled = false;
            eye.transform.SetParent(f.Root.transform, false);
            eye.transform.SetPositionAndRotation(There, Quaternion.LookRotation(new Vector3(0f, -0.35f, -2f)));
            var weapon = f.Root.AddComponent<WeaponController>();
            weapon.Init(eye, f.Input, WeaponDefinition.CreateRuntimeDefault(WeaponCatalog.CorvinRifle));
            weapon.InfiniteReserve = false;
            weapon.CatalogStats = true;
            Figure(f.Root.transform, PrimitiveType.Capsule, new Vector3(0f, 0.72f, 2.3f), new Vector3(0.46f, 0.72f, 0.3f));
            Figure(f.Root.transform, PrimitiveType.Sphere, new Vector3(0f, 1.58f, 2.3f), new Vector3(0.2f, 0.25f, 0.22f));
            f.Session = f.Root.AddComponent<NetSession>();
            f.Session.Joined += () => f.Match = NetMatch.Create(f.Root.transform, f.Session, eye, weapon);
            f.Session.Ended += why => f.Ended = why;
            var info = host.HostInfo;
            info.Ip = "127.0.0.1";
            Assert.IsTrue(f.Session.Connect(info, name, PlayerFlags.None), "no attempt was made to join");
            return f;
        }

        private static void Figure(Transform parent, PrimitiveType shape, Vector3 at, Vector3 size)
        {
            var go = GameObject.CreatePrimitive(shape);
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.position = at;
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = RuntimeMaterials.Lit("Friend", new Color(0.42f, 0.44f, 0.47f), 0f, 0.2f);
        }

        // ------------------------------------------------------------------ the player's eyes

        private VisualElement Named(string name)
        {
            var e = _root.Hud.Root.panel.visualTree.Q(name);
            Assert.IsNotNull(e, "the screens have no " + name);
            return e;
        }

        private string Text(string label) => ((Label)Named(label)).text ?? "";

        private RfButton Labelled(string key)
        {
            string text = RfStrings.Get(key);
            return Menu.Shell.Current.Query<RfButton>().Where(b => b.Text == text).First();
        }

        private static bool Shown(VisualElement e)
        {
            if (e == null || e.panel == null || e.worldBound.width < 1f || e.worldBound.height < 1f) return false;
            for (var v = e; v != null; v = v.hierarchy.parent)
                if (v.resolvedStyle.display == DisplayStyle.None || v.resolvedStyle.visibility == Visibility.Hidden) return false;
            return true;
        }

        private IEnumerator At(string screen)
        {
            for (double end = Time.realtimeSinceStartupAsDouble + 15.0; Menu.Current != screen || Menu.Shell.IsBusy; )
            {
                if (Time.realtimeSinceStartupAsDouble > end) Fail("the screen \"" + screen + "\" does not come; there is \"" + Menu.Current + "\"");
                yield return null;
            }
        }

        /// <summary>No menu, the weapon in the hands and its buttons there.</summary>
        private IEnumerator InPlay() =>
            Until(() => Menu.Current == null && _root.Weapon.gameObject.activeInHierarchy && Shown(Named("btn-fire")), 15f, "the weapon and its buttons do not come");

        private IEnumerator Until(Func<bool> done, float seconds, string otherwise)
        {
            for (double end = Time.realtimeSinceStartupAsDouble + seconds; !done(); )
            {
                if (Time.realtimeSinceStartupAsDouble > end) Fail(otherwise);
                yield return null;
            }
        }

        private static IEnumerator Wait(float seconds)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            for (int frames = 0; frames < 5 || Time.realtimeSinceStartupAsDouble < end; frames++) yield return null;
        }

        /// <summary>Says what is wrong, with a picture of it and where the screens lie.</summary>
        private void Fail(string why)
        {
            var say = new StringBuilder("[screens]");
            foreach (var d in _root.GetComponentsInChildren<UIDocument>(true))
                say.Append(' ').Append(d.name).Append(' ').Append(d.rootVisualElement == null ? "none" : d.rootVisualElement.worldBound.ToString()).Append(';');
            Debug.Log(say.ToString());
            var seen = See();
            UiV2SnapshotTests.Print("game_failed_" + TestContext.CurrentContext.Test.Name + ".png", seen.EncodeToPNG());
            Object.Destroy(seen);
            Assert.Fail(why);
        }

        /// <summary>What does not stop a player and is still wrong.</summary>
        private void NoFaults()
        {
            Assert.AreEqual(_faults, BootDiagnostics.Report.FrameFaults, "a script was switched off: " + BootDiagnostics.Report.FirstError);
            Assert.IsEmpty(_wasteful, "these take memory frame after frame");
        }

        private void Picture(string file)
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
        /// The last frame of the clip: the room and the weapon as bright as on the screen, in a video's shape, with none
        /// of the buttons in it (they are drawn into another picture here, and must not find their way in).
        /// </summary>
        private void Filmed(string file)
        {
            var frame = _root.Recorder.LastFrame;
            Assert.IsNotNull(frame, "the clip has no picture");
            var clip = Read(frame, TextureFormat.RGB24, false);
            UiV2SnapshotTests.Print(file, clip.EncodeToPNG());
            Assert.AreEqual(16f / 9f, (float)frame.width / frame.height, 0.01f);
            var light = Read(_large, TextureFormat.RGBAHalf, true);
            // The lower four fifths of both: the watermark is above them.
            float seen = 0f, filmed = 0f;
            int n = 0;
            for (int i = 0; i < 400; i++)
            {
                float u = (i % 20 + 0.5f) / 20f, v = (i / 20 + 0.5f) / 20f * 0.8f;
                float wide = Height * 16f / 9f;
                seen += Byte(light.GetPixel((int)((Width - wide) / 2f + u * wide), (int)(v * Height)).g);
                filmed += clip.GetPixel((int)(u * frame.width), (int)(v * frame.height)).g * 255f;
                n++;
            }
            Object.Destroy(light);
            Object.Destroy(clip);
            Debug.Log("[clip] brightness " + (filmed / n).ToString("0") + " in the video, " + (seen / n).ToString("0") + " on the screen");
            Assert.AreEqual(seen / n, filmed / n, 8f, "a video is not as bright as the screen");
        }

        /// <summary>
        /// The room and the weapon with the screens over them, blended in linear light as on a phone. The screens
        /// draw into a texture of their own, with their colours already multiplied by how much they cover.
        /// </summary>
        private Texture2D See()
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

        private static Texture2D Read(RenderTexture from, TextureFormat format, bool linear)
        {
            var tex = new Texture2D(from.width, from.height, format, false, linear);
            var was = RenderTexture.active;
            RenderTexture.active = from;
            tex.ReadPixels(new Rect(0, 0, from.width, from.height), 0, 0);
            RenderTexture.active = was;
            return tex;
        }

        private static byte Byte(float linear) => (byte)Mathf.RoundToInt(Mathf.LinearToGammaSpace(Mathf.Clamp01(linear)) * 255f);

        // ------------------------------------------------------------------ drawn for the first time

        /// <summary>Notes which versions of which shaders are drawn from now on.</summary>
        private static GraphicsStateCollection Trace()
        {
            var seen = new GraphicsStateCollection();
            seen.BeginTrace();
            return seen;
        }

        /// <summary>Lists what play drew for the first time, although the rehearsal is there to show it before (DECISIONS 165).</summary>
        private static void First(string what, GraphicsStateCollection before, GraphicsStateCollection play)
        {
            play.EndTrace();
            var drawn = new List<GraphicsStateCollection.ShaderVariant>();
            play.GetVariants(drawn);
            var say = new StringBuilder("[rehearsal] ").Append(what).Append(": ").Append(before.variantCount).Append(" versions drawn before play, ")
                .Append(drawn.Count).Append(" in play\n");
            foreach (var v in drawn)
            {
                if (before.ContainsVariant(v.shader, v.passId, v.keywords)) continue;
                say.Append("[rehearsal] new: ").Append(v.shader.name).Append(", pass ").Append(v.passId.PassIndex);
                foreach (var k in v.keywords) say.Append(' ').Append(k.name);
                say.Append('\n');
            }
            Debug.Log(say.ToString());
            Object.Destroy(before);
            Object.Destroy(play);
        }

        // ------------------------------------------------------------------ memory

        /// <summary>
        /// Plays <paramref name="frames"/> frames of a sixtieth of a second and lists what took memory in them, by
        /// the engine's own count. A phone clears that up in the middle of a fight, so a script of the game may take
        /// some when something happens, and next to nothing in every frame.
        /// </summary>
        private IEnumerator Watch(string what, int frames, Action eachFrame)
        {
#if UNITY_EDITOR
            Time.captureDeltaTime = 1f / 60f;
            for (int i = 0; i < 10; i++) { eachFrame?.Invoke(); yield return null; }
            ProfilerDriver.ClearAllFrames();
            ProfilerDriver.profileEditor = false;
            UnityEngine.Profiling.Profiler.enabled = true;
            ProfilerDriver.enabled = true;
            for (int i = 0; i < frames; i++) { eachFrame?.Invoke(); yield return null; }
            ProfilerDriver.enabled = false;
            UnityEngine.Profiling.Profiler.enabled = false;
            Time.captureDeltaTime = 0f;
            yield return null;

            var took = new Dictionary<string, Vector2>(); // in how many frames, and how many bytes
            var own = new Dictionary<string, float>();
            int seen = 0;
            for (int f = Mathf.Max(0, ProfilerDriver.firstFrameIndex); f <= ProfilerDriver.lastFrameIndex; f++)
                using (var frame = ProfilerDriver.GetHierarchyFrameDataView(f, 0, HierarchyFrameDataView.ViewModes.MergeSamplesWithTheSameName,
                                                                            HierarchyFrameDataView.columnGcMemory, false))
                {
                    if (frame == null || !frame.valid) continue;
                    seen++;
                    own.Clear();
                    Collect(frame, frame.GetRootItemID(), own);
                    foreach (var kv in own)
                    {
                        took.TryGetValue(kv.Key, out var sum);
                        took[kv.Key] = sum + new Vector2(1f, kv.Value);
                    }
                }
            if (seen < frames / 2) _wasteful.Add(what + ": the engine counted " + seen + " frames of " + frames);

            var ours = new HashSet<string>();
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                if (assembly.GetName().Name.StartsWith("Roomfire.") && !assembly.GetName().Name.StartsWith("Roomfire.Tests"))
                    foreach (var type in assembly.GetTypes())
                        if (typeof(MonoBehaviour).IsAssignableFrom(type)) ours.Add(type.Name);
            var list = new List<KeyValuePair<string, Vector2>>(took);
            list.Sort((a, b) => b.Value.y.CompareTo(a.Value.y));
            var say = new StringBuilder("[memory] ").Append(what).Append(", ").Append(seen).Append(" frames\n");
            foreach (var kv in list)
            {
                var script = Regex.Match(kv.Key, @"(\w+)\.(Update|LateUpdate|FixedUpdate)\(\)");
                bool our = script.Success && ours.Contains(script.Groups[1].Value);
                if (our || kv.Value.y >= 40f * seen)
                    say.Append("[memory] ").Append(our ? "* " : "  ").Append(kv.Key).Append(": ").Append((kv.Value.y / seen).ToString("0")).Append(" bytes a frame, in ")
                       .Append((int)kv.Value.x).Append(" frames\n");
                if (our && kv.Value.x > seen / 3f && kv.Value.y > Crumbs * seen) _wasteful.Add(what + ": " + kv.Key);
            }
            Debug.Log(say.ToString());
#else
            for (int i = 0; i < frames; i++) { eachFrame?.Invoke(); yield return null; }
#endif
        }

#if UNITY_EDITOR
        /// <summary>What each part of the frame took itself, without the parts under it.</summary>
        private static float Collect(HierarchyFrameDataView frame, int id, Dictionary<string, float> own)
        {
            var parts = new List<int>();
            frame.GetItemChildren(id, parts);
            float below = 0f;
            foreach (int part in parts)
            {
                if (frame.GetItemColumnDataAsFloat(part, HierarchyFrameDataView.columnGcMemory) <= 0f || frame.GetItemName(part) == "GC.Alloc") continue;
                below += Collect(frame, part, own);
            }
            float all = frame.GetItemColumnDataAsFloat(id, HierarchyFrameDataView.columnGcMemory);
            if (all - below < 1f || id == frame.GetRootItemID()) return all;
            string name = frame.GetItemName(id);
            own.TryGetValue(name, out float sum);
            own[name] = sum + all - below;
            return all;
        }
#endif
    }
}
