using System;
using Roomfire.Core;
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
    /// Defend the Room overlay: scan guide, health, wave and score, wave banner, damage arcs toward
    /// the enemy that hit and the mark for a shot that met a drone (the same elements as multiplayer),
    /// marks for the drones that are out of the picture and the run-over panel. Text is rewritten only
    /// when a value changes.
    /// </summary>
    public sealed class PveHud : MonoBehaviour
    {
        private const float BannerSeconds = 1.6f;
        /// <summary>A new drone is introduced in a break from here to there, by what is left of it (s): between CLEAR and the next WAVE.</summary>
        private const float NewsFrom = WaveRules.BreakSeconds - 2f, NewsTo = 0.3f;

        private UIDocument _doc;
        private SafeArea _safe;
        private Button _recap, _scanStart;
        private VisualElement _root, _scan, _over, _healthFill, _scanFill, _record, _overXpFill, _news;
        private DamageArcs _damage;
        private WayMarks _ways;
        private HitMarker _hitmarker;
        private float _hitAt = float.NegativeInfinity;
        private Transform _view;
        private Label _health, _wave, _left, _score, _banner, _scanText, _scanFloor, _scanWalls, _overWave, _overBest, _overKills, _overScore, _overXp, _newsName, _newsText;
        private float _bannerUntil;
        private int _shownHealth = -1, _shownWave = -1, _shownLeft = -1, _shownScore = -1, _shownBreak = -1, _shownWalls = -1;
        private bool _shownFloor, _shownBreakMode, _hasNews, _shownNews;
        private ScanStep _shownStep;
        private string[] _waveText = new string[0];

        public event Action StartNowRequested;
        public event Action PlayAgainRequested;
        public event Action MenuRequested;
        /// <summary>Which way to turn for what is out of the picture.</summary>
        public WayMarks Ways => _ways;
        /// <summary>WATCH RECAP on the run-over screen.</summary>
        public event Action RecapRequested;

        public void Init(GameConfig config)
        {
            enabled = false; // no Update until Init has finished: a half-built view would throw every frame
            _doc = UiDocuments.Add(this, config.PanelSettings, 5, "UI/PveHud");
            var root = _doc.rootVisualElement;
            foreach (var s in config.Styles) if (s != null) root.styleSheets.Add(s);
            var own = Roomfire.UI.V2.RfTheme.Sheet("UI/PveHud");
            if (own != null) root.styleSheets.Add(own);
            _safe = SafeArea.Attach(_doc);
            ColorScheme.Attach(root);

            _root = root.Q("pve");
            _scan = root.Q("pve-scan");
            _over = root.Q("pve-over");
            _healthFill = root.Q("pve-health-fill");
            _scanFill = root.Q("pve-scan-fill");
            _damage = root.Q<DamageArcs>("pve-damage");
            _ways = root.Q<WayMarks>("pve-ways");
            _hitmarker = root.Q<HitMarker>("pve-hitmarker");
            _safe.Changed += SetInsets;
            SetInsets();
            _record = root.Q("pve-over-record");
            _health = root.Q<Label>("pve-health-value");
            _wave = root.Q<Label>("pve-wave");
            _left = root.Q<Label>("pve-left");
            _score = root.Q<Label>("pve-score");
            _banner = root.Q<Label>("pve-banner");
            _news = root.Q("pve-news");
            _newsName = root.Q<Label>("pve-news-name");
            _newsText = root.Q<Label>("pve-news-text");
            _scanText = root.Q<Label>("pve-scan-text");
            _scanFloor = root.Q<Label>("pve-scan-floor");
            _scanWalls = root.Q<Label>("pve-scan-walls");
            _overWave = root.Q<Label>("pve-over-wave");
            _overBest = root.Q<Label>("pve-over-best");
            _overKills = root.Q<Label>("pve-over-kills");
            _overScore = root.Q<Label>("pve-over-score");
            _overXp = root.Q<Label>("pve-over-xp");
            _overXpFill = root.Q("pve-over-xp-fill");

            _scanStart = root.Q<Button>("pve-scan-start");
            _scanStart.clicked += () => StartNowRequested?.Invoke();
            root.Q<Button>("pve-again").clicked += () => PlayAgainRequested?.Invoke();
            root.Q<Button>("pve-menu").clicked += () => MenuRequested?.Invoke();
            _recap = root.Q<Button>("pve-recap");
            _recap.clicked += () => RecapRequested?.Invoke();

            _waveText = new string[100];
            for (int i = 0; i < _waveText.Length; i++) _waveText[i] = "WAVE " + i;
            Hide();
            enabled = true;
        }

        private void SetInsets()
        {
            _damage.SetInsets(_safe.Left, _safe.Top, _safe.Right, _safe.Bottom);
            _ways.SetInsets(_safe.Left, _safe.Top, _safe.Right, _safe.Bottom);
            _hitmarker.style.translate = new Translate(_safe.CentreOffset.x, _safe.CentreOffset.y);
        }

        public void Hide()
        {
            _root.AddToClassList("rf-hidden");
            _scan.AddToClassList("rf-hidden");
            _over.AddToClassList("rf-hidden");
            _safe.SetBackdrop(null);
            Clear();
        }

        private void Clear()
        {
            _damage.Clear();
            _ways.Clear();
            _hitmarker.Clear();
        }

        public void ShowScan()
        {
            SetStatus(PveHealth.Max, 1, 0, 0, 0f); // the run's first picture has what it starts with, not what the last one left
            _left.text = "";
            _root.RemoveFromClassList("rf-hidden");
            _root.RemoveFromClassList("rf-pve--over");
            _over.AddToClassList("rf-hidden");
            _scan.RemoveFromClassList("rf-hidden");
            _safe.SetBackdrop(null); // the player has to see the room they scan
            _root.AddToClassList("rf-pve--scan");
            _shownWalls = -1;
            _shownFloor = true;
            Say(ScanStep.Floor);
            SetScan(ScanStep.Floor, true, false, 0, 0f);
        }

        /// <param name="knows">The phone knows where in the room it is, so a run could start.</param>
        public void SetScan(ScanStep step, bool knows, bool floor, int walls, float progress)
        {
            if (step != _shownStep) Say(step);
            if (_scanStart.enabledSelf != knows) _scanStart.SetEnabled(knows);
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

        private void Say(ScanStep step)
        {
            _shownStep = step;
            _scanText.text = RoomWords.Of(step);
            _scan.EnableInClassList("rf-pve__scan--trouble", step > ScanStep.Walls);
        }

        public void ShowPlaying()
        {
            _root.RemoveFromClassList("rf-hidden");
            _root.RemoveFromClassList("rf-pve--scan");
            _root.RemoveFromClassList("rf-pve--over");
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
            _hasNews &= breakMode;
            bool news = _hasNews && breakRemaining < NewsFrom && breakRemaining > NewsTo;
            if (news != _shownNews)
            {
                _shownNews = news;
                _news.EnableInClassList("rf-pve__news--out", !news);
            }
        }

        /// <summary>The next wave brings a drone that the player does not know: the break that begins now says how to beat it.</summary>
        public void Introduce(string drone, string advice)
        {
            _newsName.text = drone;
            _newsText.text = advice;
            _hasNews = true;
        }

        public void ShowBanner(string text)
        {
            _banner.text = text;
            _banner.RemoveFromClassList("rf-hidden");
            _banner.RemoveFromClassList("rf-pve__banner--out");
            _bannerUntil = Time.time + BannerSeconds; // by the run's clock, as the break: what comes after it is not over it
        }

        /// <summary>
        /// A hit of <paramref name="amount"/> from the enemy at <paramref name="source"/> (world): an
        /// arc round the crosshair toward it, kept aimed from <paramref name="view"/> (the camera) as
        /// the player turns, and a flash on the screen edge.
        /// </summary>
        public void ShowDamage(Vector3 source, float amount, Transform view)
        {
            _view = view;
            _damage.Show(DamageArcs.AnySource, source, amount, Time.unscaledTime);
        }

        /// <summary>A shot met a drone. With reduce flashing at most three marks a second, as the crosshair's own flash; the one that destroys it always shows.</summary>
        public void ShowHit(HitConfirmKind kind)
        {
            float now = Time.unscaledTime;
            if (kind != HitConfirmKind.Elimination && !DamageFeedback.CanRestartFlash(now - _hitAt, AccessibilitySettings.ReduceFlashing)) return;
            _hitAt = now;
            _hitmarker.Show(kind, now);
        }

        /// <summary>
        /// Run-over results. <paramref name="recap"/> shows WATCH RECAP (a recap is being built);
        /// <paramref name="earned"/>, <paramref name="level"/> and <paramref name="levelUp"/> are PlayerLevel's.
        /// </summary>
        public void ShowOver(int wave, int best, int kills, int score, bool newBest, bool recap, string earned, float level, bool levelUp)
        {
            _root.RemoveFromClassList("rf-hidden");
            _scan.AddToClassList("rf-hidden");
            _over.RemoveFromClassList("rf-hidden");
            _root.AddToClassList("rf-pve--over");
            _safe.SetBackdrop(SafeArea.Backdrop);
            Clear();
            _recap.EnableInClassList("rf-hidden", !recap);
            _overWave.text = NumberText.Get(wave);
            _overBest.text = NumberText.Get(best);
            _overKills.text = NumberText.Get(kills);
            _overScore.text = NumberText.Get(score);
            _record.EnableInClassList("rf-hidden", !newBest);
            _overXp.text = earned;
            _overXpFill.style.width = Length.Percent(Mathf.Clamp01(level) * 100f);
            // The finger that turned the player, or fired, as the run ended does not mean PLAY AGAIN or MENU.
            Roomfire.UI.V2.RfMotion.SetInert(_over, true);
            Roomfire.UI.V2.RfMotion.OnceTheGlassIsClear(_over, () =>
            {
                Roomfire.UI.V2.RfMotion.SetInert(_over, false);
                if (levelUp) Roomfire.UI.V2.UiFeedback.Play(UiCues.LevelUp); // by then the player's own fall has been heard
            });
        }

        // An exception here would repeat every frame: it switches this off once and is listed on the boot overlay.
        private void Update()
        {
            try { UpdateFrame(); }
            catch (System.Exception e) { BootDiagnostics.FrameFault(this, "PveHud.Update", e); }
        }

        private void UpdateFrame()
        {
            _damage.Tick(_view, Time.unscaledTime);
            _hitmarker.Tick(Time.unscaledTime);
            if (_bannerUntil > 0f && Time.time >= _bannerUntil)
            {
                _bannerUntil = 0f;
                _banner.AddToClassList("rf-pve__banner--out");
            }
        }
    }
}
