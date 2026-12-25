using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.Recording
{
    public enum MatchOutcome { Victory, Defeat, Draw }

    /// <summary>Everything the recap cards show about the player's match.</summary>
    public struct RecapData
    {
        public string PlayerName;
        public string ModeName;
        public MatchOutcome Outcome;
        public int Kills;
        public int Deaths;
        public float Accuracy; // 0..1
        public bool IsMvp;
        /// <summary>Replaces VICTORY/DEFEAT/DRAW when set (PvE: "WAVE 7").</summary>
        public string ResultText;
        /// <summary>Replaces MVP on the badge when set (PvE: "NEW BEST").</summary>
        public string BadgeText;
        /// <summary>Shown in place of K/D when set: every run of PvE ends with one death, which makes K/D the kills again.</summary>
        public int? Score;

        public static RecapData From(PlayerState p, string playerName, GameModeKind mode, MatchOutcome outcome, bool mvp)
        {
            return new RecapData
            {
                PlayerName = playerName,
                ModeName = ModeNames.Of(mode),
                Outcome = outcome,
                Kills = p.Kills,
                Deaths = p.Deaths,
                Accuracy = p.Accuracy,
                IsMvp = mvp,
            };
        }
    }

    public static class ModeNames
    {
        public static string Of(GameModeKind m)
        {
            switch (m)
            {
                case GameModeKind.TeamDeathmatch: return "TEAM DEATHMATCH";
                case GameModeKind.FreeForAll: return "FREE FOR ALL";
                case GameModeKind.Domination: return "DOMINATION";
                case GameModeKind.CaptureTheFlag: return "CAPTURE THE FLAG";
                case GameModeKind.KillConfirmed: return "KILL CONFIRMED";
                case GameModeKind.SearchAndDestroy: return "SEARCH AND DESTROY";
                case GameModeKind.GunGame: return "GUN GAME";
                default: return m.ToString().ToUpperInvariant();
            }
        }
    }

    /// <summary>
    /// Renders the intro, stats and outro cards with UI Toolkit into the recap's frame (1920x1080 for
    /// the 16:9 recap, 1080x1920 for its 9:16 version), so the cards use the same fonts, tokens and
    /// vector shapes as the HUD. The panel is 1080 units on the frame's shorter side, so type keeps
    /// its size in either shape; the root carries rc-root--wide or rc-root--tall for the layout.
    /// Motion is driven per output frame by SetTime, which keeps offline rendering deterministic.
    /// </summary>
    public sealed class RecapCards : MonoBehaviour
    {
        public enum Card { None, Intro, Stats, Outro }

        private UIDocument _doc;
        private RenderTexture _target;
        private VisualElement _intro, _stats, _outro, _mark;
        private Label _mvp;
        private Label _introName, _introMode, _introResult, _kills, _kd, _kdLabel, _acc, _slogan, _cta;
        private Texture2D _logo;
        private Card _shown = Card.None;

        public RenderTexture Target => _target;

        public static RecapCards Create(Transform parent, int width, int height)
        {
            var go = new GameObject("RecapCards");
            go.transform.SetParent(parent, false);
            var cards = go.AddComponent<RecapCards>();
            cards.Build(width, height);
            return cards;
        }

        private void Build(int width, int height)
        {
            _target = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "RecapCards" };
            _target.Create();
            // The v2 panel's text settings and ICU data come with it: the headline asks for the advanced text generator.
            var built = Resources.Load<PanelSettings>("UI/v2/Generated/RfPanelSettings");
            var settings = built != null ? Instantiate(built) : ScriptableObject.CreateInstance<PanelSettings>();
            settings.targetTexture = _target;
            settings.scaleMode = PanelScaleMode.ConstantPixelSize;
            float scale = Mathf.Min(width, height) / 1080f;
            settings.scale = scale;
            settings.clearColor = true;
            settings.colorClearValue = new Color(14 / 255f, 15 / 255f, 16 / 255f, 1f);
            settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("UI/RoomfireTheme");
            settings.sortingOrder = -100;

            _doc = gameObject.AddComponent<UIDocument>();
            _doc.panelSettings = settings;
            _doc.visualTreeAsset = Resources.Load<VisualTreeAsset>("UI/RecapCards");
            var root = _doc.rootVisualElement;
            root.styleSheets.Add(Roomfire.UI.V2.RfTheme.Sheet("UI/Tokens"));
            root.styleSheets.Add(Roomfire.UI.V2.RfTheme.Sheet("UI/RecapCards"));
            var fonts = Roomfire.UI.V2.RfTheme.Sheet("UI/v2/Generated/HudFonts"); // built with the project; the TTFs serve without it
            if (fonts != null) root.styleSheets.Add(fonts);
            root.Q("cards").AddToClassList(width >= height ? "rc-root--wide" : "rc-root--tall");

            _intro = root.Q("intro");
            _stats = root.Q("stats");
            _outro = root.Q("outro");
            _mark = root.Q("outro-mark");
            _mvp = root.Q<Label>("stats-mvp");
            _introName = root.Q<Label>("intro-name");
            _introMode = root.Q<Label>("intro-mode");
            _introResult = root.Q<Label>("intro-result");
            _kills = root.Q<Label>("stat-kills");
            _kd = root.Q<Label>("stat-kd");
            _kdLabel = root.Q<Label>("stat-kd-label");
            _acc = root.Q<Label>("stat-acc");
            _slogan = root.Q<Label>("outro-slogan");
            _cta = root.Q<Label>("outro-cta");

            _logo = LogoRasterizer.Render(Mathf.RoundToInt(540 * scale));
            _mark.style.backgroundImage = new StyleBackground(_logo);
            _mark.style.height = 540f * _logo.height / _logo.width; // panel units: 1080 on the short side
        }

        public void SetData(in RecapData d)
        {
            _introName.text = string.IsNullOrEmpty(d.PlayerName) ? "PLAYER" : d.PlayerName.ToUpperInvariant();
            _introMode.text = d.ModeName;
            _introResult.text = !string.IsNullOrEmpty(d.ResultText) ? d.ResultText : d.Outcome == MatchOutcome.Victory ? "VICTORY" : d.Outcome == MatchOutcome.Defeat ? "DEFEAT" : "DRAW";
            _kills.text = d.Kills.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _kd.text = d.Score.HasValue ? d.Score.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : Scoring.FormatKd(d.Kills, d.Deaths);
            _kdLabel.text = d.Score.HasValue ? "SCORE" : "K/D";
            _acc.text = Mathf.RoundToInt(d.Accuracy * 100f).ToString(System.Globalization.CultureInfo.InvariantCulture) + "%";
            _mvp.text = !string.IsNullOrEmpty(d.BadgeText) ? d.BadgeText : "MVP";
            _mvp.EnableInClassList("rc-visible", d.IsMvp);
        }

        /// <summary>Shows a card at local time t (seconds since the card began) of a card lasting `length`.</summary>
        public void SetTime(Card card, float t, float length)
        {
            if (card != _shown)
            {
                _intro.EnableInClassList("rc-visible", card == Card.Intro);
                _stats.EnableInClassList("rc-visible", card == Card.Stats);
                _outro.EnableInClassList("rc-visible", card == Card.Outro);
                _shown = card;
            }
            switch (card)
            {
                case Card.Intro:
                    Ease(_introName, t, 0f, 0.25f, 24f);
                    Ease(_introMode, t, 0.08f, 0.25f, 16f);
                    break;
                case Card.Stats:
                    Ease(_kills.parent, t, 0f, 0.3f, 32f);
                    Ease(_kd.parent, t, 0.08f, 0.3f, 32f);
                    Ease(_acc.parent, t, 0.16f, 0.3f, 32f);
                    Ease(_mvp, t, 0.4f, 0.3f, 16f);
                    break;
                case Card.Outro:
                    // Mark settles from 1.12x to 1x while fading in; then the words follow; hold to the end.
                    float m = Smooth(Mathf.Clamp01(t / 0.6f));
                    _mark.style.opacity = m;
                    _mark.style.scale = new Scale(Vector3.one * Mathf.Lerp(1.12f, 1f, m));
                    Ease(_slogan, t, 0.45f, 0.35f, 16f);
                    Ease(_cta, t, 0.7f, 0.35f, 16f);
                    break;
            }
        }

        private static void Ease(VisualElement e, float t, float delay, float duration, float rise)
        {
            float k = Smooth(Mathf.Clamp01((t - delay) / duration));
            e.style.opacity = k;
            e.style.translate = new Translate(0, (1f - k) * rise);
        }

        private static float Smooth(float x) => 1f - (1f - x) * (1f - x) * (1f - x); // ease-out cubic

        private void OnDestroy()
        {
            if (_doc != null && _doc.panelSettings != null) Destroy(_doc.panelSettings);
            if (_target != null) { _target.Release(); Destroy(_target); }
            if (_logo != null) Destroy(_logo);
        }
    }
}
