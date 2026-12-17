using Roomfire.CameraRig;
using Roomfire.Enemies;
using Roomfire.Multiplayer;
using Roomfire.Recording;
using Roomfire.UI;
using Roomfire.Weapons;
using UnityEngine;
using UnityEngine.SceneManagement;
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

            Config = GameConfig.Instance;
            Application.targetFrameRate = Config.TargetFrameRate;
            QualitySettings.vSyncCount = 0;
            UnityEngine.Screen.sleepTimeout = SleepTimeout.NeverSleep;
            UnityEngine.Screen.orientation = ScreenOrientation.Portrait;

            Rig = ArRig.Create(transform);
            BodyCheckSetup.Install(Rig);
            Weapon = WeaponRig.Create(Rig.WorldCamera, Input, Config.GetWeapon(Config.DefaultWeaponId), Config);
            Weapon.gameObject.SetActive(false);

            var uiGo = new GameObject("UI");
            uiGo.transform.SetParent(transform, false);
            Hud = uiGo.AddComponent<HudController>();
            Hud.Init(Config, Input, Rig.WorldCamera);
            Hud.BindWeapon(Weapon.Controller);
            Hud.CamModeRequested += EnterCamMode;
            Hud.MenuRequested += OpenPause;
            Hud.PveRequested += EnterPve;
            Hud.MpRequested += EnterMp;

            Recorder = gameObject.AddComponent<ClipRecorder>();
            Recorder.Init(Rig, Hud);
            Hud.RecordToggled += Recorder.Toggle;

            Share = gameObject.AddComponent<ShareScreen>();
            Share.Init(Config);
            Recorder.ShareScreen = Share;
            PostMatch = gameObject.AddComponent<PostMatchFlow>();
            PostMatch.Init(Rig, Share);

            Decals = ImpactDecals.Create(transform);
            Decals.Bind(Weapon.Controller);
            Scanner = Rig.gameObject.AddComponent<RoomScanner>();
            Scanner.Init(Rig);
            var pveHud = uiGo.AddComponent<PveHud>();
            pveHud.Init(Config);
            Pve = gameObject.AddComponent<PveDirector>();
            Pve.Init(Config, Rig, Weapon, pveHud, Scanner, PostMatch);
            Pve.ExitRequested += ShowMenu;

            var mpHud = uiGo.AddComponent<MpHud>();
            mpHud.Init(Config);
            Mp = gameObject.AddComponent<MpFlow>();
            Mp.Init(Config, Rig, Weapon, mpHud, PostMatch);
            Mp.ExitRequested += ShowMenu;
            Mp.WeaponHudRequested += OnMpWeaponHud;

            Pause = uiGo.AddComponent<PauseSheet>();
            Pause.Init(Config);
            Pause.Closed += () => Time.timeScale = 1f;
            Pause.ReanchorRequested += () => Mp.Reanchor();
            Pause.LeaveConfirmed += LeaveFromPause;
            // The sheet belongs to the weapon HUD: anything that takes the HUD away (results, menu) closes it.
            Hud.ScreenShown += s => { if (s != UiScreen.Hud) Pause.Close(); };

            Hud.Show(UiScreen.Safety);
        }

        private bool _cameraDenied;

        private void OnEnable() => ARSession.stateChanged += OnArStateChanged;

        private void OnDisable() => ARSession.stateChanged -= OnArStateChanged;

        private void OnArStateChanged(ARSessionStateChangedEventArgs e)
        {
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
                _cameraDenied = !granted;
                if (granted) ShowCamMode();
                else Hud.ShowToast("Camera access is off. Tap CAM MODE again to open Settings.", 5f);
            }));
        }

        private void ShowCamMode()
        {
            Weapon.gameObject.SetActive(true);
            Hud.SetModeLabel("CAM MODE");
            Hud.SetRecordButtonVisible(true);
            Hud.Show(UiScreen.Hud);
        }

        private void EnterPve()
        {
            if (!CameraPermission.Granted)
            {
                StartCoroutine(CameraPermission.Request(granted =>
                {
                    if (granted) EnterPve();
                    else Hud.ShowToast("Defend the Room needs the camera to see your room.", 5f);
                }));
                return;
            }
            Weapon.gameObject.SetActive(true);
            Hud.SetModeLabel("DEFEND THE ROOM");
            Hud.SetRecordButtonVisible(false);
            Hud.Show(UiScreen.Hud);
            Pve.Enter();
        }

        private void EnterMp()
        {
            if (!CameraPermission.Granted)
            {
                StartCoroutine(CameraPermission.Request(granted =>
                {
                    if (granted) EnterMp();
                    else Hud.ShowToast("Playing with friends needs the camera to share the room.", 5f);
                }));
                return;
            }
            Weapon.gameObject.SetActive(false);
            Hud.Show(UiScreen.None);
            Mp.Enter();
        }

        /// <summary>Multiplayer match running (weapon and its HUD on) or lobby / results (off).</summary>
        private void OnMpWeaponHud(bool on, string modeName)
        {
            if (!Mp.IsActive) return;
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
            if (Pause.IsOpen) return;
            Hud.CancelFire();
            var options = new PauseOptions();
            if (Mp.IsActive)
            {
                if (!Mp.InMatch) return;
                options.Note = "The match keeps running while this is open.";
                options.ReanchorLabel = Mp.IsHost ? "SHOW ORIGIN MARKER" : "RE-SCAN ORIGIN MARKER";
                options.LeaveTitle = "LEAVE THE MATCH?";
                options.LeaveText = Mp.IsHost
                    ? "You are hosting. Leaving closes the room and ends the match for everyone."
                    : "You leave the room. The match goes on without you.";
            }
            else if (Pve.IsActive)
            {
                options.LeaveTitle = "END THIS RUN?";
                options.LeaveText = "The run stops here and does not count toward your best wave.";
                Time.timeScale = 0f;
            }
            else
            {
                options.LeaveTitle = "LEAVE CAM MODE?";
                options.LeaveText = Recorder.IsRecording ? "The clip being recorded stops." : null;
            }
            Pause.Open(in options);
        }

        private void LeaveFromPause()
        {
            if (Mp.IsActive) Mp.LeaveMatch();
            else ShowMenu();
        }

        private void ShowMenu()
        {
            if (Recorder.IsRecording) Recorder.Toggle();
            if (Pve.IsActive) Pve.Exit();
            if (Mp.IsActive) Mp.Exit(notify: false);
            Share.Close();
            Weapon.gameObject.SetActive(false);
            Hud.Show(UiScreen.Menu);
        }

        private void Update()
        {
            Input.Poll(Hud.FireHeld);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }
    }
}
