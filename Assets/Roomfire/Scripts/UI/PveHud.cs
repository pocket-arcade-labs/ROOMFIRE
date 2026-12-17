using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI
{
    /// <summary>Cached number strings so HUD counters never allocate while values stay under 10000.</summary>
    public static class NumberText
    {
        private static string[] _table;

        public static string Get(int v)
        {
            if (_table == null)
            {
                _table = new string[10000];
                for (int i = 0; i < _table.Length; i++) _table[i] = i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            return v >= 0 && v < _table.Length ? _table[v] : v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// Defend the Room overlay: scan guide, health, wave and score, wave banner, directional damage
    /// edges and the run-over panel. Text is rewritten only when a value changes.
    /// </summary>
    public sealed class PveHud : MonoBehaviour
    {
        private const float BannerSeconds = 1.6f;
        private const float EdgeFadePerSecond = 2.2f;

        private UIDocument _doc;
        private SafeArea _safe;
        private Button _recap;
        private VisualElement _root, _scan, _over, _healthFill, _scanFill, _edgeL, _edgeR, _edgeT, _edgeB, _record;
        private Label _health, _wave, _left, _score, _banner, _scanFloor, _scanWalls, _overWave, _overBest, _overKills, _overScore;
        private float _edgeLA, _edgeRA, _edgeTA, _edgeBA, _bannerUntil;
        private int _shownHealth = -1, _shownWave = -1, _shownLeft = -1, _shownScore = -1, _shownBreak = -1, _shownWalls = -1;
        private bool _shownFloor, _shownBreakMode;
        private string[] _waveText = new string[0];

        public event Action StartNowRequested;
        public event Action PlayAgainRequested;
        public event Action MenuRequested;
        /// <summary>WATCH RECAP on the run-over screen.</summary>
        public event Action RecapRequested;

        public void Init(GameConfig config)
        {
            _doc = gameObject.AddComponent<UIDocument>();
            _doc.panelSettings = config.PanelSettings;
            _doc.sortingOrder = 5;
            _doc.visualTreeAsset = Resources.Load<VisualTreeAsset>("UI/PveHud");
            var root = _doc.rootVisualElement;
            foreach (var s in config.Styles) if (s != null) root.styleSheets.Add(s);
            var own = Resources.Load<StyleSheet>("UI/PveHud");
            if (own != null) root.styleSheets.Add(own);
            _safe = SafeArea.Attach(_doc);
            ColorScheme.Attach(root);

            _root = root.Q("pve");
            _scan = root.Q("pve-scan");
            _over = root.Q("pve-over");
            _healthFill = root.Q("pve-health-fill");
            _scanFill = root.Q("pve-scan-fill");
            _edgeL = root.Q("pve-damage-left");
            _edgeR = root.Q("pve-damage-right");
            _edgeT = root.Q("pve-damage-top");
            _edgeB = root.Q("pve-damage-bottom");
            _record = root.Q("pve-over-record");
            _health = root.Q<Label>("pve-health-value");
            _wave = root.Q<Label>("pve-wave");
            _left = root.Q<Label>("pve-left");
            _score = root.Q<Label>("pve-score");
            _banner = root.Q<Label>("pve-banner");
            _scanFloor = root.Q<Label>("pve-scan-floor");
            _scanWalls = root.Q<Label>("pve-scan-walls");
            _overWave = root.Q<Label>("pve-over-wave");
            _overBest = root.Q<Label>("pve-over-best");
            _overKills = root.Q<Label>("pve-over-kills");
            _overScore = root.Q<Label>("pve-over-score");

            root.Q<Button>("pve-scan-start").clicked += () => StartNowRequested?.Invoke();
            root.Q<Button>("pve-again").clicked += () => PlayAgainRequested?.Invoke();
            root.Q<Button>("pve-menu").clicked += () => MenuRequested?.Invoke();
            _recap = root.Q<Button>("pve-recap");
            _recap.clicked += () => RecapRequested?.Invoke();

            _waveText = new string[100];
            for (int i = 0; i < _waveText.Length; i++) _waveText[i] = "WAVE " + i;
            Hide();
        }

        public void Hide()
        {
            _root.AddToClassList("rf-hidden");
            _scan.AddToClassList("rf-hidden");
            _over.AddToClassList("rf-hidden");
            _safe.SetBackdrop(null);
        }

        public void ShowScan()
        {
            _root.RemoveFromClassList("rf-hidden");
            _over.AddToClassList("rf-hidden");
            _scan.RemoveFromClassList("rf-hidden");
            _safe.SetBackdrop(SafeArea.BackdropDim);
            _shownWalls = -1;
            _shownFloor = true;
            SetScan(false, 0, 0f);
        }

        public void SetScan(bool floor, int walls, float progress)
        {
            if (floor != _shownFloor)
            {
                _shownFloor = floor;
                // The count says done as well as the ok colour does.
                _scanFloor.text = floor ? "FLOOR 1 / 1" : "FLOOR 0 / 1";
                _scanFloor.EnableInClassList("rf-pve__check--done", floor);
            }
            if (walls != _shownWalls)
            {
                _shownWalls = walls;
                _scanWalls.text = walls >= 2 ? "WALLS 2 / 2" : walls == 1 ? "WALLS 1 / 2" : "WALLS 0 / 2";
                _scanWalls.EnableInClassList("rf-pve__check--done", walls >= 2);
            }
            _scanFill.style.width = Length.Percent(Mathf.Clamp01(progress) * 100f);
        }

        public void ShowPlaying()
        {
            _root.RemoveFromClassList("rf-hidden");
            _scan.AddToClassList("rf-hidden");
            _over.AddToClassList("rf-hidden");
            _safe.SetBackdrop(null);
            _shownHealth = _shownWave = _shownLeft = _shownScore = _shownBreak = -1;
        }

        public void SetStatus(float health, int wave, int remaining, int score, float breakRemaining)
        {
            int h = Mathf.CeilToInt(health);
            if (h != _shownHealth)
            {
                _shownHealth = h;
                _health.text = NumberText.Get(h);
                _healthFill.style.width = Length.Percent(Mathf.Clamp(h, 0, 100));
                _root.EnableInClassList("rf-pve--hurt", h < 35);
            }
            bool breakMode = breakRemaining > 0f;
            if (wave != _shownWave || breakMode != _shownBreakMode)
            {
                _shownWave = wave;
                _shownBreakMode = breakMode;
                int shownWave = breakMode ? wave + 1 : wave;
                _wave.text = breakMode ? (wave == 0 ? "GET READY" : "NEXT WAVE") : shownWave < _waveText.Length ? _waveText[shownWave] : "WAVE " + shownWave;
                _shownLeft = _shownBreak = -1;
            }
            if (breakMode)
            {
                int b = Mathf.CeilToInt(breakRemaining);
                if (b != _shownBreak) { _shownBreak = b; _left.text = NumberText.Get(b); }
            }
            else if (remaining != _shownLeft)
            {
                _shownLeft = remaining;
                _left.text = remaining == 1 ? "1 LEFT" : NumberText.Get(remaining) + " LEFT";
            }
            if (score != _shownScore) { _shownScore = score; _score.text = NumberText.Get(score); }
        }

        public void ShowBanner(string text)
        {
            _banner.text = text;
            _banner.RemoveFromClassList("rf-hidden");
            _banner.RemoveFromClassList("rf-pve__banner--out");
            _bannerUntil = Time.unscaledTime + BannerSeconds;
        }

        /// <summary>Flashes the screen edge toward the source. <paramref name="localDir"/> is in camera space.</summary>
        public void ShowDamage(Vector3 localDir, float strength)
        {
            float a = Mathf.Clamp01(0.35f + strength);
            if (Mathf.Abs(localDir.x) > Mathf.Abs(localDir.z) * 0.6f)
            {
                if (localDir.x < 0f) _edgeLA = a; else _edgeRA = a;
            }
            else if (localDir.z < 0f) { _edgeBA = a; _edgeLA = Mathf.Max(_edgeLA, a * 0.5f); _edgeRA = Mathf.Max(_edgeRA, a * 0.5f); }
            else _edgeTA = Mathf.Max(_edgeTA, a * 0.6f);
            if (localDir.y > 0.5f) _edgeTA = a;
        }

        /// <summary>Run-over results. <paramref name="recap"/> shows WATCH RECAP (a recap is being built).</summary>
        public void ShowOver(int wave, int best, int kills, int score, bool newBest, bool recap)
        {
            _root.RemoveFromClassList("rf-hidden");
            _scan.AddToClassList("rf-hidden");
            _over.RemoveFromClassList("rf-hidden");
            _safe.SetBackdrop(SafeArea.Backdrop);
            _recap.EnableInClassList("rf-hidden", !recap);
            _overWave.text = NumberText.Get(wave);
            _overBest.text = NumberText.Get(best);
            _overKills.text = NumberText.Get(kills);
            _overScore.text = NumberText.Get(score);
            _record.EnableInClassList("rf-hidden", !newBest);
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            Fade(_edgeL, ref _edgeLA, dt);
            Fade(_edgeR, ref _edgeRA, dt);
            Fade(_edgeT, ref _edgeTA, dt);
            Fade(_edgeB, ref _edgeBA, dt);
            if (_bannerUntil > 0f && Time.unscaledTime >= _bannerUntil)
            {
                _bannerUntil = 0f;
                _banner.AddToClassList("rf-pve__banner--out");
            }
        }

        private static void Fade(VisualElement e, ref float a, float dt)
        {
            if (a <= 0f) return;
            a = Mathf.Max(0f, a - EdgeFadePerSecond * dt);
            e.style.opacity = a;
        }
    }
}
