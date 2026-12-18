using Roomfire.CameraRig;
using Roomfire.Enemies;
using Roomfire.Multiplayer;
using Roomfire.Recording;
using Roomfire.UI;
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
                Application.targetFrameRate = Config.TargetFrameRate;
                QualitySettings.vSyncCount = 0;
                UnityEngine.Screen.sleepTimeout = SleepTimeout.NeverSleep;
                UnityEngine.Screen.orientation = ScreenOrientation.Portrait;
            });
            if (Config == null) return;

            Stage("AR rig", () =>
            {
                Rig = ArRig.Create(transform);
                // Availability only (no camera, no prompt): an unsupported phone is told so at once.
                if (Rig.IsAr) StartCoroutine(ARSession.CheckAvailability());
            });
            Stage("UI", () =>
            {
                var uiGo = new GameObject("UI");
                uiGo.transform.SetParent(transform, false);
                _uiGo = uiGo;
                Hud = uiGo.AddComponent<HudController>();
                // Subscribed before Init: if a cosmetic part of Init throws, the menu still works.
                Hud.CamModeRequested += EnterCamMode;
                Hud.MenuRequested += OpenPause;
                Hud.PveRequested += EnterPve;
                Hud.MpRequested += EnterMp;
                Hud.ScreenShown += s => BootDiagnostics.GameHudShowing(s == UiScreen.Hud);
                Hud.Init(Config, Input, Rig != null ? Rig.WorldCamera : null);
            });
            // Its own stage: if part of the HUD failed to build, the notice may still show.
            if (Hud != null)
                Stage("safety notice", () =>
                {
                    Hud.Show(UiScreen.Safety);
                    WatchUiLayout();
                });
            if (Rig == null) return;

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
                Recorder = gameObject.AddComponent<ClipRecorder>();
                Recorder.Init(Rig, Hud);
                Hud.RecordToggled += Recorder.Toggle;
            });
            Stage("share and post-match", () =>
            {
                Share = gameObject.AddComponent<ShareScreen>();
                Share.Init(Config);
                if (Recorder != null) Recorder.ShareScreen = Share;
                PostMatch = gameObject.AddComponent<PostMatchFlow>();
                PostMatch.Init(Rig, Share);
            });
            Stage("impact decals", () =>
            {
                NeedWeapon();
                Decals = ImpactDecals.Create(transform);
                Decals.Bind(Weapon.Controller);
            });
            Stage("room scanner", () =>
            {
                Scanner = Rig.gameObject.AddComponent<RoomScanner>();
                Scanner.Init(Rig);
            });
            Stage("defend the room", () =>
            {
                NeedWeapon();
                var pveHud = _uiGo.AddComponent<PveHud>();
                pveHud.Init(Config);
                Pve = gameObject.AddComponent<PveDirector>();
                Pve.Init(Config, Rig, Weapon, pveHud, Scanner, PostMatch);
                Pve.ExitRequested += ShowMenu;
            });
            Stage("multiplayer", () =>
            {
                NeedWeapon();
                var mpHud = _uiGo.AddComponent<MpHud>();
                mpHud.Init(Config);
                Mp = gameObject.AddComponent<MpFlow>();
                Mp.Init(Config, Rig, Weapon, mpHud, PostMatch);
                Mp.ExitRequested += ShowMenu;
                Mp.WeaponHudRequested += OnMpWeaponHud;
            });
            Stage("pause sheet", () =>
            {
                Pause = _uiGo.AddComponent<PauseSheet>();
                Pause.Init(Config);
                Pause.Closed += () => Time.timeScale = 1f;
                Pause.ReanchorRequested += () => { if (Mp != null) Mp.Reanchor(); };
                Pause.LeaveConfirmed += LeaveFromPause;
                // The sheet belongs to the weapon HUD: anything that takes the HUD away (results, menu) closes it.
                Hud.ScreenShown += s => { if (s != UiScreen.Hud) Pause.Close(); };
            });
            if (!_uiUp) BootDiagnostics.Stage("waiting for the UI to lay out");
        }

        private GameObject _uiGo;
        private bool _uiUp;

        private void NeedWeapon()
        {
            if (Weapon == null) throw new System.InvalidOperationException("needs the weapon, which did not start");
        }

        private void Stage(string name, System.Action build)
        {
            BootDiagnostics.Stage(name);
            try
            {
                build();
            }
            catch (System.Exception e)
            {
                BootDiagnostics.Fail(name, e);
            }
        }

        /// <summary>The boot overlay hides once the HUD document has a real size and has then been drawn for a few frames.</summary>
        private void WatchUiLayout()
        {
            var root = Hud.Root;
            if (root == null) return;
            root.RegisterCallback<GeometryChangedEvent>(OnUiGeometry);
        }

        private void OnUiGeometry(GeometryChangedEvent e)
        {
            var root = Hud.Root;
            if (_uiUp || root == null || root.panel == null || e.newRect.width < 1f || e.newRect.height < 1f) return;
            _uiUp = true;
            root.UnregisterCallback<GeometryChangedEvent>(OnUiGeometry);
            BootDiagnostics.UiLaidOut();
        }

        private bool _cameraDenied;

        private void OnEnable() => ARSession.stateChanged += OnArStateChanged;

        private void OnDisable() => ARSession.stateChanged -= OnArStateChanged;

        private void OnArStateChanged(ARSessionStateChangedEventArgs e)
        {
            if (Hud == null) return;
            if (e.state == ARSessionState.Unsupported)
                Hud.ShowToast("This phone does not support AR tracking", 6f);
            else if (e.state == ARSessionState.NeedsInstall)
                Hud.ShowToast("Install Google Play Services for AR to play", 6f);
        }

        private void EnterCamMode()
        {
            if (_cameraDenied && !CameraPermission.Granted)
            {
                CameraPermission.OpenSettings();
                return;
            }
            StartCoroutine(CameraPermission.Request(granted =>
            {
                OnCameraAnswer(granted);
                if (granted) ShowCamMode();
                else Hud.ShowToast("Camera access is off. Tap CAM MODE again to open Settings.", 5f);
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
            if (granted && Rig != null) Rig.StartSession();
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
            Weapon.gameObject.SetActive(true);
            Hud.SetModeLabel("CAM MODE");
            Hud.SetRecordButtonVisible(true);
            Hud.Show(UiScreen.Hud);
        }

        private void EnterPve()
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
                    else Hud.ShowToast("Defend the Room needs the camera to see your room. Tap again to open Settings.", 5f);
                }));
                return;
            }
            OnCameraAnswer(true);
            if (Missing(Pve, "Defend the Room")) return;
            Weapon.gameObject.SetActive(true);
            Hud.SetModeLabel("DEFEND THE ROOM");
            Hud.SetRecordButtonVisible(false);
            Hud.Show(UiScreen.Hud);
            Pve.Enter();
        }

        private void EnterMp()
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
                    if (granted) EnterMp();
                    else Hud.ShowToast("Playing with friends needs the camera to share the room. Tap again to open Settings.", 5f);
                }));
                return;
            }
            OnCameraAnswer(true);
            if (Missing(Mp, "Playing with friends")) return;
            Weapon.gameObject.SetActive(false);
            Hud.Show(UiScreen.None);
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
            Hud.CancelFire();
            var options = new PauseOptions();
            if (Mp != null && Mp.IsActive)
            {
                if (!Mp.InMatch) return;
                options.Note = "The match keeps running while this is open.";
                options.ReanchorLabel = Mp.IsHost ? "SHOW ORIGIN MARKER" : "RE-SCAN ORIGIN MARKER";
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

        private void LeaveFromPause()
        {
            if (Mp != null && Mp.IsActive) Mp.LeaveMatch();
            else ShowMenu();
        }

        private void ShowMenu()
        {
            if (Recorder != null && Recorder.IsRecording) Recorder.Toggle();
            if (Pve != null && Pve.IsActive) Pve.Exit();
            if (Mp != null && Mp.IsActive) Mp.Exit(notify: false);
            if (Share != null) Share.Close();
            if (Weapon != null) Weapon.gameObject.SetActive(false);
            Hud.Show(UiScreen.Menu);
        }

        private void Update()
        {
            if (Hud != null) Input.Poll(Hud.FireHeld);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }
    }
}
