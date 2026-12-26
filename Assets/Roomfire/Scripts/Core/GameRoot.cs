using Roomfire.Audio;
using Roomfire.CameraRig;
using Roomfire.Effects;
using Roomfire.Enemies;
using Roomfire.Multiplayer;
using Roomfire.Recording;
using Roomfire.UI;
using Roomfire.UI.V2;
using Roomfire.Weapons;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using UnityEngine.XR.ARFoundation;

namespace Roomfire
{
    /// <summary>
    /// Composition root. Builds the whole app from code when the Boot scene loads:
    /// AR rig, first-person weapon, HUD and clip recorder. Flow: safety notice → menu → Cam Mode.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class GameRoot : MonoBehaviour
    {
        public const string BootSceneName = "Boot";

        public static GameRoot Instance { get; private set; }

        public GameConfig Config { get; private set; }
        public ArRig Rig { get; private set; }
        public WeaponRig Weapon { get; private set; }
        public HudController Hud { get; private set; }
        public PauseSheet Pause { get; private set; }
        public ClipRecorder Recorder { get; private set; }
        public ShareScreen Share { get; private set; }
        public PostMatchFlow PostMatch { get; private set; }
        public RoomScanner Scanner { get; private set; }
        public PveDirector Pve { get; private set; }
        public MpFlow Mp { get; private set; }
        public ImpactDecals Decals { get; private set; }
        public ImpactFx Effects { get; private set; }
        public Rehearsal Rehearsal { get; private set; }
        public PlayerInputState Input { get; } = new PlayerInputState();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoBoot()
        {
            if (Instance != null || SceneManager.GetActiveScene().name != BootSceneName) return;
            new GameObject("ROOMFIRE").AddComponent<GameRoot>();
        }

        private void Awake()
        {
            if (Instance != null)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);

            // Each subsystem is its own stage: one that throws is reported on the boot overlay and
            // the rest still start, so a failure can never leave a blank screen. The safety notice
            // is shown as soon as the UI exists, before the heavier subsystems are built.
            Stage("config", () =>
            {
                Config = GameConfig.Instance;
                Application.targetFrameRate = BrowserPage.Is ? -1 : Config.TargetFrameRate; // a browser draws with its screen
                QualitySettings.vSyncCount = 0;
                UnityEngine.Screen.sleepTimeout = SleepTimeout.NeverSleep;
                if (!BrowserPage.Is) ScreenOrientationPolicy.ApplyLandscape(); // there the page sees to it
            });
            if (Config == null) return;

            Stage("AR rig", () =>
            {
                Rig = ArRig.Create(transform);
                Rig.NoSession += NoRoom;
                Rig.Stepped += firm => { if (Effects != null) Effects.Sounds.Here("tread", 0.5f + 0.5f * firm); };
                // Availability only (no camera, no prompt), for the start-up report and for what NoRoom says.
                if (Rig.IsAr) StartCoroutine(ARSession.CheckAvailability());
            });
            Stage("sounds", () =>
            {
                GameSounds.Warm();
                Haptics.Prepare();
                UiFeedback.Sound = UiSounds.Create(transform);
                UiFeedback.Haptics = new UiVibrations();
            });
            Stage("UI", () =>
            {
                var uiGo = new GameObject("UI");
                uiGo.transform.SetParent(transform, false);
                Hud = uiGo.AddComponent<HudController>();
                // Subscribed before Init: if a cosmetic part of Init throws, the menu still works.
                Hud.CamModeRequested += EnterCamMode;
                Hud.MenuRequested += OpenPause;
                Hud.PveRequested += EnterPve;
                Hud.MpRequested += EnterMp;
                Hud.ScreenShown += s => BootDiagnostics.GameHudShowing(s == UiScreen.Hud);
                Hud.Init(Config, Input, Rig != null ? Rig.WorldCamera : null);
                if (Rig != null && (Rig.IsAr || BrowserPage.Is))
                {
                    Hud.MoveByFinger(by => { if (Rig.Look != null) Rig.Look.Turn(by); });
                    Hud.Walks = BrowserPage.Is; // where the player's own room can be had, only in the virtual one (ReadyMadeRoom)
                }
            });
            // Before the notice, which shows on it; without it the HUD document's own notice and menu show.
            if (Hud != null)
                Stage("menus", () =>
                {
                    var menu = View<MenuView>("Menus");
                    menu.Init(Config);
                    menu.Menu.State.NoRoomChoice = Rig == null || !Rig.HasOwnRoom; // without a camera there is only the virtual one
                    menu.Profile = s =>
                    {
                        MpFlow.FillProfile(s, Config.DefaultWeaponId);
                        s.BestWave = PlayerPrefs.GetInt(PveDirector.BestWaveKey, 0);
                    };
                    menu.Menu.SafetyAccepted += () => Hud.Show(UiScreen.Menu);
                    menu.Menu.CamRequested += EnterCamMode;
                    menu.Menu.PveRequested += EnterPve;
                    menu.Menu.FriendsRequested += EnterMp;
                    menu.Menu.WeaponPicked += id => { if (Mp == null) MpFlow.KeepWeapon(id); }; // the solo modes take it from there
                    menu.Menu.Shell.BackFirst = Back;
                    Hud.MenuView = menu;
                });
            // Its own stage: if part of the HUD failed to build, the notice may still show.
            if (Hud != null)
                Stage("safety notice", () =>
                {
                    Hud.Show(UiScreen.Safety);
                    WatchUiLayout();
                });
            if (Rig == null) return;
            if (BrowserPage.Is) BrowserPage.Create(Rig, OnPageCamera);

            Stage("body check", () => BodyCheckSetup.Install(Rig));
            Stage("weapon", () =>
            {
                Weapon = WeaponRig.Create(Rig.WorldCamera, Input, Config.GetWeapon(Config.DefaultWeaponId), Config);
                Weapon.gameObject.SetActive(false);
                if (Hud != null) Hud.BindWeapon(Weapon.Controller);
            });
            if (Hud == null) return;

            Stage("recorder", () =>
            {
                // Parts that are assigned only after Init returns sit on their own GameObject, so a
                // throwing Init leaves nothing half-built that a later stage could pick up.
                var recorder = Part<ClipRecorder>("ClipRecorder");
                recorder.Init(Rig, Hud);
                Hud.RecordToggled += recorder.Toggle;
                Recorder = recorder;
            });
            Stage("share screen", () =>
            {
                var share = View<ShareScreen>("ShareScreen");
                share.Init(Config);
                Share = share;
                if (Recorder != null) Recorder.ShareScreen = Share;
            });
            Stage("post-match", () =>
            {
                NeedPart(Share, "the share screen");
                var postMatch = Part<PostMatchFlow>("PostMatch");
                postMatch.Init(Rig, Hud, Share);
                PostMatch = postMatch;
            });
            Stage("room scanner", () =>
            {
                var scanner = Part<RoomScanner>("RoomScanner", Rig.transform);
                scanner.Init(Rig);
                Scanner = scanner;
            });
            Stage("impact effects", () =>
            {
                NeedWeapon();
                Decals = ImpactDecals.Create(transform);
                Effects = ImpactFx.Create(transform, Rig, Scanner);
                Effects.Bind(Weapon.Controller);
            });
            // Nothing here needs a running AR session: plane and image tracking attach when a mode
            // starts them (RoomScanner.BeginScan, OriginMarker.BeginScan), after the session runs.
            Stage("defend the room", () =>
            {
                NeedWeapon();
                NeedPart(Scanner, "the room scanner");
                NeedPart(PostMatch, "the post-match flow");
                NeedPart(Effects, "the impact effects");
                var pveHud = View<PveHud>("PveHud");
                pveHud.Init(Config);
                var pve = Part<PveDirector>("DefendTheRoom");
                pve.Init(Config, Rig, Weapon, pveHud, Scanner, PostMatch, Effects);
                pve.ExitRequested += ShowMenu;
                pve.ScanChanged += on => Hud.SetOut(on);
                pve.RunOver += () => { if (Pause != null) Pause.Close(); }; // opened in the very frame of the last hit
                pve.Faulted += () => ModeFaulted("Defend the Room");
                Pve = pve; // only once it is whole: a mode that half-started is reported as missing
            });
            Stage("multiplayer", () =>
            {
                if (BrowserPage.Is) return; // no page can open a room for others (EnterMp says so)
                NeedWeapon();
                NeedPart(PostMatch, "the post-match flow");
                var mpHud = View<MpHud>("MpHud");
                mpHud.Init(Config);
                if (Hud.MenuView != null) mpHud.UseMenu(Hud.MenuView);
                var mp = Part<MpFlow>("Multiplayer");
                mp.Init(Config, Rig, Weapon, mpHud, PostMatch, Effects);
                mp.ExitRequested += ShowMenu;
                mp.Faulted += () => ModeFaulted("The match");
                mp.WeaponHudRequested += OnMpWeaponHud;
                mp.OutChanged += on => Hud.SetOut(on);
                Mp = mp;
            });
            Stage("pause sheet", () =>
            {
                var pause = View<PauseSheet>("PauseSheet");
                pause.Init(Config);
                if (Hud.MenuView != null) pause.UseMenu(Hud.MenuView);
                pause.Closed += () => Time.timeScale = 1f;
                pause.ReanchorRequested += () => { if (Mp != null) Mp.Reanchor(); };
                pause.LeaveConfirmed += LeaveFromPause;
                Pause = pause;
                // The sheet belongs to the weapon HUD: anything that takes the HUD away (results, menu) closes it.
                Hud.ScreenShown += s => { if (s != UiScreen.Hud && Pause != null) Pause.Close(); };
            });
            Stage("rehearsal", () =>
            {
                Rehearsal = Part<Rehearsal>("Rehearsal");
                Hud.ScreenShown += s => { if (s == UiScreen.Hud) Rehearsal.Run(Rig); };
            });
            if (!_uiUp) BootDiagnostics.Stage("waiting for the UI to lay out");
        }

        private bool _uiUp;
        private VisualElement _firstScreen;

        private void NeedWeapon()
        {
            if (Weapon == null) throw new System.InvalidOperationException("needs the weapon, which did not start");
        }

        private static void NeedPart(Object part, string what)
        {
            if (part == null) throw new System.InvalidOperationException("needs " + what + ", which did not start");
        }

        // GameObjects made by the stage that is running; destroyed if it throws, so nothing it half
        // built runs Update on missing parts (build #9 logged 3106 errors that way, DECISIONS 83).
        private readonly System.Collections.Generic.List<GameObject> _stageObjects = new System.Collections.Generic.List<GameObject>(4);

        /// <summary>
        /// A UI view on its own GameObject beside the HUD's, never under it: each view adds a UIDocument, and
        /// Unity allows one per GameObject and lays one under another out below that one's content, off the
        /// screen (DECISIONS 159).
        /// </summary>
        private T View<T>(string name) where T : Component
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            _stageObjects.Add(go);
            return go.AddComponent<T>();
        }

        /// <summary>
        /// A part on its own GameObject (under the root unless a parent is given), holding everything
        /// its Init builds: never added to a GameObject another stage owns, where a failed stage's
        /// half-built component would outlive the cleanup below.
        /// </summary>
        private T Part<T>(string name, Transform parent = null) where T : Component
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent != null ? parent : transform, false);
            _stageObjects.Add(go);
            return go.AddComponent<T>();
        }

        private void Stage(string name, System.Action build)
        {
            BootDiagnostics.Stage(name);
            _stageObjects.Clear();
            try
            {
                build();
            }
            catch (System.Exception e)
            {
                BootDiagnostics.Fail(name, e);
                // Inactive at once (Destroy waits for the end of the frame), then gone.
                foreach (var go in _stageObjects)
                {
                    if (go == null) continue;
                    go.SetActive(false);
                    Destroy(go);
                }
            }
            _stageObjects.Clear();
        }

        /// <summary>
        /// The boot overlay hides once the screen that shows first has a real size and has then been drawn for a
        /// few frames. The HUD's own size says nothing about the menus: it stood while they were off the screen.
        /// </summary>
        private void WatchUiLayout()
        {
            _firstScreen = Hud.MenuView != null && Hud.MenuView.Showing ? Hud.MenuView.Menu.Shell.Root : Hud.Root;
            if (_firstScreen != null) _firstScreen.RegisterCallback<GeometryChangedEvent>(OnUiGeometry);
        }

        private void OnUiGeometry(GeometryChangedEvent e)
        {
            if (_uiUp || _firstScreen.panel == null || e.newRect.width < 1f || e.newRect.height < 1f) return;
            _uiUp = true;
            _firstScreen.UnregisterCallback<GeometryChangedEvent>(OnUiGeometry);
            BootDiagnostics.UiLaidOut();
        }

        private bool _cameraDenied;
        private System.Action _mode; // opens the mode the player chose last

        /// <summary>
        /// The AR session did not start, and no mode can do without the room: back to the home screen, which says so
        /// and opens the mode again if the player wants to (DECISIONS 167). A phone that is offline and lacks Google's
        /// service reports the same as one that cannot run AR at all, so nobody is told the latter for certain.
        /// </summary>
        internal void NoRoom()
        {
            if (Hud == null) return;
            bool install = ARSession.state is ARSessionState.NeedsInstall or ARSessionState.Installing;
            ShowMenu();
            if (Hud.MenuView != null && Hud.MenuView.Showing)
                Hud.MenuView.Menu.SayNoAr(install, _mode ?? EnterCamMode, () => { if (StartedWith.WithoutAr) GoWithout(); });
            else
                Hud.ShowToast(RfStrings.Get(install ? "menu.ar.install_body" : "menu.ar.failed_body"), 6f);
        }

        /// <summary>A test build on a virtual phone: no room, and no camera to see people with.</summary>
        private void GoWithout()
        {
            Rig.GoWithout();
            BodyCheckSetup.Remove();
        }

        /// <summary>
        /// A solo mode opens in the room that is chosen on the home screen (DECISIONS 206), and a match always in the real
        /// one. True for the virtual room, which needs neither the camera nor AR.
        /// </summary>
        private bool ReadyMadeRoom(bool alone = true)
        {
            if (Rig == null || !Rig.HasOwnRoom) return false;
            bool made = alone && Hud.MenuView != null && Hud.MenuView.Ready && Hud.MenuView.Menu.State.VirtualRoom;
            Rig.UseVirtualRoom(made);
            Hud.Walks = made;
            return made;
        }

        /// <summary>
        /// Browser version: the page has the phone's camera (DECISIONS 218), so the player's own room can be chosen on the home
        /// screen, and is. Or the page has lost it again: whoever plays there is taken back to the menu.
        /// </summary>
        internal void OnPageCamera(bool there)
        {
            if (Rig == null || Rig.IsAr || Hud == null) return;
            bool playing = _filming || (Pve != null && Pve.IsActive);
            if (!there && Rig.OnPage && playing)
            {
                ShowMenu();
                Hud.ShowToast("The camera is off. Play in the virtual room, or open the page again.", 6f);
            }
            Rig.UsePageCamera(there);
            if (!there) Hud.Walks = true;
            else if (!playing) Rig.UseVirtualRoom(false); // from now on the page is asked for pictures, so its camera stays on
            if (Hud.MenuView == null || !Hud.MenuView.Ready) return;
            Hud.MenuView.Menu.State.NoRoomChoice = !there;
            Hud.MenuView.Menu.State.VirtualRoom = false;
            Hud.MenuView.Menu.Refresh();
        }

        private void EnterCamMode()
        {
            _mode = EnterCamMode;
            if (ReadyMadeRoom())
            {
                ShowCamMode();
                return;
            }
            if (_cameraDenied && !CameraPermission.Granted)
            {
                CameraPermission.OpenSettings();
                return;
            }
            StartCoroutine(CameraPermission.Request(granted =>
            {
                OnCameraAnswer(granted);
                if (granted) ShowCamMode();
                else Hud.ShowToast("Camera access is off. Tap CAM MODE again to open Settings, or play in the virtual room.", 5f);
            }));
        }

        /// <summary>
        /// Camera answered: with access the AR session starts (the first time), so the system prompt
        /// and the camera image come only after the safety notice and a camera mode tap.
        /// </summary>
        private void OnCameraAnswer(bool granted)
        {
            _cameraDenied = !granted;
            BootDiagnostics.CameraAnswered(granted);
            if (!granted || Rig == null) return;
            // Every real iPhone has AR, so a session there never says that it did not start: on Apple's simulator it throws in every frame.
            if (StartedWith.WithoutAr && Application.platform == RuntimePlatform.IPhonePlayer) GoWithout();
            if (!Rig.GoesWithout) Rig.StartSession();
        }

        /// <summary>A mode did not start in this boot (its stage failed); the boot overlay has the reason.</summary>
        private bool Missing(object part, string what)
        {
            if (part != null) return false;
            Hud.ShowToast(what + " did not start on this phone. Hold three fingers on the screen for details.", 5f);
            return true;
        }

        private void ShowCamMode()
        {
            if (Missing(Weapon, "The weapon")) return;
            EquipLoadout();
            Weapon.Controller.Refill(); // it may be the one the last run was played with
            LookAtRoom(FxSetting.Filming);
            Weapon.gameObject.SetActive(true);
            Hud.SetModeLabel("CAM MODE");
            Hud.SetRecordButtonVisible(!BrowserPage.Is); // no video encoder there
            Hud.Show(UiScreen.Hud);
            SayHowToMove();
        }

        private bool _saidHowToMove, _saidHowToStand;

        /// <summary>
        /// The first time in the virtual room of a phone that has another, and in the player's own as a page's camera shows it.
        /// Where there is only the photographed one, the page has said it before the game starts.
        /// </summary>
        private void SayHowToMove()
        {
            if (Rig.OnPage)
            {
                if (!_saidHowToStand) Hud.ShowToast("Face a wall, then turn with the phone", 5f);
                _saidHowToStand = true;
                return;
            }
            if (_saidHowToMove || !Rig.HasOwnRoom || !Rig.InVirtualRoom) return;
            _saidHowToMove = true;
            Hud.ShowToast("Left thumb walks, right thumb turns", 5f);
        }

        /// <summary>
        /// A camera mode opens: the phone looks for the real walls, floor and things shots will mark, and for
        /// people, who never get a mark. Defend the Room scans by itself, and only recognises people where
        /// the AR session does it anyway: ML Kit on Android would cost frames the drones need. Nobody is in the
        /// virtual room.
        /// </summary>
        private void LookAtRoom(FxSetting setting)
        {
            bool alone = setting == FxSetting.Alone;
            Rig.GiveUpOldRoom(); // nothing stands in it yet
            if (Effects != null) Effects.Setting = setting;
            BodyCheckSetup.SetActive(!Rig.InVirtualRoom && (!alone || Application.platform == RuntimePlatform.IPhonePlayer));
            if (Rig.InVirtualRoom && Effects != null) Effects.Colour.Set(new Color(0.38f, 0.37f, 0.35f), 0.62f); // not what the camera saw last
            Rig.SetSurfaces(BodyCheckSetup.Running);
            if (!alone && Scanner != null) Scanner.BeginQuiet();
            _filming = setting == FxSetting.Filming;
        }

        private void LeaveRoom()
        {
            _filming = false;
            if (Effects != null) Effects.Clear();
            if (Scanner != null) Scanner.Stop();
            BodyCheckSetup.SetActive(false);
            if (Rig != null) Rig.SetSurfaces(false);
        }

        private bool _filming;

        /// <summary>The solo modes play with the weapon picked in the armoury.</summary>
        private void EquipLoadout()
        {
            var def = Config.GetWeapon(MpFlow.SavedWeapon(Config.DefaultWeaponId));
            if (def != null && Weapon.Controller.Definition != def) Weapon.Equip(def);
        }

        private void EnterPve()
        {
            _mode = EnterPve;
            if (!ReadyMadeRoom())
            {
                if (_cameraDenied && !CameraPermission.Granted)
                {
                    CameraPermission.OpenSettings();
                    return;
                }
                if (!CameraPermission.Granted)
                {
                    StartCoroutine(CameraPermission.Request(granted =>
                    {
                        OnCameraAnswer(granted);
                        if (granted) EnterPve();
                        else Hud.ShowToast("Camera access is off. Tap DEFEND THE ROOM again to open Settings, or play in the virtual room.", 5f);
                    }));
                    return;
                }
                OnCameraAnswer(true);
            }
            if (Missing(Pve, "Defend the Room")) return;
            EquipLoadout();
            LookAtRoom(FxSetting.Alone);
            Weapon.gameObject.SetActive(true);
            Hud.SetModeLabel("DEFEND THE ROOM");
            Hud.SetRecordButtonVisible(false);
            Hud.Show(UiScreen.Hud);
            Pve.Enter();
            SayHowToMove();
        }

        private void EnterMp()
        {
            if (BrowserPage.Is)
            {
                Hud.ShowToast(RfStrings.Get("menu.browser.friends"), 5f);
                return;
            }
            _mode = EnterMp;
            ReadyMadeRoom(alone: false);
            if (_cameraDenied && !CameraPermission.Granted)
            {
                CameraPermission.OpenSettings();
                return;
            }
            if (!CameraPermission.Granted)
            {
                StartCoroutine(CameraPermission.Request(granted =>
                {
                    OnCameraAnswer(granted);
                    if (granted) EnterMp();
                    else Hud.ShowToast("Playing with friends needs the camera to share the room. Tap again to open Settings.", 5f);
                }));
                return;
            }
            OnCameraAnswer(true);
            if (Missing(Mp, "Playing with friends")) return;
            Weapon.gameObject.SetActive(false);
            Hud.Show(UiScreen.None);
            LookAtRoom(FxSetting.Match);
            Mp.Enter();
        }

        /// <summary>Multiplayer match running (weapon and its HUD on) or lobby / results (off).</summary>
        private void OnMpWeaponHud(bool on, string modeName)
        {
            if (Mp == null || !Mp.IsActive) return;
            Weapon.gameObject.SetActive(on);
            if (on)
            {
                Hud.SetModeLabel(modeName);
                Hud.SetRecordButtonVisible(false);
                Hud.Show(UiScreen.Hud);
            }
            else Hud.Show(UiScreen.None);
        }

        /// <summary>MENU during play: the pause sheet. Defend the Room freezes; a multiplayer match cannot.</summary>
        private void OpenPause()
        {
            if (Pause == null || Pause.IsOpen) return;
            Hud.LetGo();
            var options = new PauseOptions();
            if (Mp != null && Mp.IsActive)
            {
                if (!Mp.InMatch) return;
                options.Note = "The match keeps running while this is open.";
                options.ReanchorLabel = Mp.IsHost ? "SHOW SYNC CODE" : "SCAN SYNC CODE AGAIN";
                options.JoinCode = Mp.LetsFriendsIn;
                options.LeaveTitle = "LEAVE THE MATCH?";
                options.LeaveText = Mp.IsHost
                    ? "You are hosting. Leaving closes the room and ends the match for everyone."
                    : "You leave the room. The match goes on without you.";
            }
            else if (Pve != null && Pve.IsActive)
            {
                options.LeaveTitle = "END THIS RUN?";
                options.LeaveText = "The run stops here and does not count toward your best wave.";
                Time.timeScale = 0f;
            }
            else
            {
                options.LeaveTitle = "LEAVE CAM MODE?";
                options.LeaveText = Recorder != null && Recorder.IsRecording ? "The clip being recorded stops." : null;
            }
            Pause.Open(in options);
        }

        /// <summary>
        /// The phone's back button or gesture where no menu has it: it leaves what lies over the game, as that one's
        /// own button does, and during play it opens the pause sheet. False: the menu that is up takes it.
        /// </summary>
        private bool Back()
        {
            if (Share != null && Share.IsOpen) Share.Close();
            else if (Hud.MenuView.Showing) return false;
            else if (Mp != null && Mp.IsActive && Mp.CoversMatch) Mp.Back();
            else if (Pve == null || !Pve.Back()) OpenPause();
            return true;
        }

        // Back from a call or another app in the middle of a run: the phone has to find the room again first,
        // so the run waits on the sheet for the player.
        private void OnApplicationPause(bool paused)
        {
            if (!paused && Pve != null && Pve.IsPlaying) OpenPause();
        }

        private void LeaveFromPause()
        {
            if (Mp != null && Mp.IsActive) Mp.LeaveMatch();
            else ShowMenu();
        }

        /// <summary>
        /// A mode's per-frame code threw and was switched off (BootDiagnostics.FrameFault): leave it
        /// for the menu and say so, in every build, instead of leaving a frozen match on screen.
        /// </summary>
        private void ModeFaulted(string what)
        {
            if (Hud == null) return;
            try
            {
                ShowMenu();
            }
            catch (System.Exception e)
            {
                // The mode is already broken; its own exit may be too. The menu still has to show.
                Debug.LogError("[ROOMFIRE] Leaving a faulted mode threw as well. " + e);
                if (Weapon != null) Weapon.gameObject.SetActive(false);
                Hud.Show(UiScreen.Menu);
            }
            Time.timeScale = 1f;
            Hud.ShowToast(what + " stopped after an error. Hold three fingers on the screen for details.", 6f);
        }

        private void ShowMenu()
        {
            if (Recorder != null && Recorder.IsRecording) Recorder.Toggle();
            if (Pve != null && Pve.IsActive) Pve.Exit();
            if (Mp != null && Mp.IsActive) Mp.Exit(notify: false);
            if (Share != null) Share.Close();
            if (Weapon != null) Weapon.gameObject.SetActive(false);
            LeaveRoom();
            Hud.Show(UiScreen.Menu);
        }

        private void Update()
        {
            ViewModelArt.Tick(); // the weapon does it too, but it sleeps in the menus and in the lobby, where the next one is picked
            if (_filming) BodyCheckSetup.Tick(); // a match does its own
            if (Hud == null) return;
            bool covered = (Pause != null && Pause.IsOpen) || (Mp != null && Mp.CoversMatch);
            Input.Poll(Hud.TakeFire(), covered || (Pve != null && Pve.IsActive && !Pve.IsPlaying) || (Share != null && Share.IsOpen));
            if (Rig != null && Rig.Look != null)
            {
                bool free = Hud.Playing && !covered && !(Share != null && Share.IsOpen);
                Rig.Look.Walk(Hud.TakeWalk(), free);
                if (Rig.Look.enabled && !Rig.OnPage) HelpTheThumb(Rig.Look, free); // in the player's own room the phone is the sight
            }
            var recorder = PostMatch != null ? PostMatch.Recorder : null;
            Hud.SetMatchRecording(recorder != null && recorder.IsRecording);
            if (recorder != null) recorder.Covered(covered);
            // A match has its own line for this, under the score. A phone that has yet to find the room gets some time for it.
            bool lost = (_filming || (Pve != null && Pve.IsPlaying)) && (Rig.Sense.Found ? Rig.Sense.Lost : Rig.Sense.ForLong);
            if (!lost) _nextLost = 0f;
            else if (Time.unscaledTime >= _nextLost)
            {
                Hud.ShowToast(RoomWords.Lost(Rig.Trouble), 4f);
                _nextLost = Time.unscaledTime + 10f; // and again for as long as it lasts
            }
            // Nobody shares a place with this phone, so after looking for the old room in vain it starts in a new one.
            if (Rig != null && Rig.Sense.ForLong && !SharedOrigin.Anchored && Rig.GiveUpOldRoom() && Effects != null) Effects.Clear();
        }

        private float _nextLost;

        /// <summary>A thumb turns the view here, and gets what a phone that is itself the sight does not need (DECISIONS 209).</summary>
        private void HelpTheThumb(EditorLookCamera look, bool free)
        {
            var chosen = Hud.MenuView != null && Hud.MenuView.Ready ? Hud.MenuView.Menu.State : null;
            look.TurnSpeed = chosen != null ? Core.AimHelp.Speed(chosen.TurnSpeed) : 1f;
            bool aims = free && Weapon != null && Weapon.isActiveAndEnabled && Weapon.Controller.IsAiming;
            look.Aim(aims, aims ? Weapon.Controller.Definition.AimZoom : 1f);
            var drone = free && (chosen == null || chosen.AimHelp) && Pve != null && Pve.IsPlaying ? Pve.AimedAt() : null;
            look.Help(drone != null ? drone.transform : null, drone != null ? drone.Radius : 0f, Hud.Aims);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }
    }
}
