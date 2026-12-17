using UnityEngine;

namespace Roomfire.Recording
{
    /// <summary>
    /// Player's recording choices, kept in PlayerPrefs: creator mode (full-match POV), HUD capture
    /// Full/Clean, creator audio, and the watermark placement (honoured only for Pro, spec §11.3).
    /// </summary>
    public static class RecordingSettings
    {
        private const string KCreator = "rf.rec.creator", KHud = "rf.rec.hud", KAudio = "rf.rec.audio",
                             KCorner = "rf.rec.wm.corner", KScale = "rf.rec.wm.scale";

        public static bool CreatorMode
        {
            get => PlayerPrefs.GetInt(KCreator, 0) == 1;
            set => PlayerPrefs.SetInt(KCreator, value ? 1 : 0);
        }

        public static HudCapture Hud
        {
            get => (HudCapture)Mathf.Clamp(PlayerPrefs.GetInt(KHud, 0), 0, 1);
            set => PlayerPrefs.SetInt(KHud, (int)value);
        }

        public static CreatorAudio Audio
        {
            get => (CreatorAudio)Mathf.Clamp(PlayerPrefs.GetInt(KAudio, 0), 0, 2);
            set => PlayerPrefs.SetInt(KAudio, (int)value);
        }

        public static WatermarkCorner WatermarkCorner
        {
            get => (WatermarkCorner)PlayerPrefs.GetInt(KCorner, (int)WatermarkCorner.TopLeft);
            set => PlayerPrefs.SetInt(KCorner, (int)value);
        }

        /// <summary>Requested watermark width as a fraction of frame width (clamped by WatermarkLayout).</summary>
        public static float WatermarkWidth
        {
            get => PlayerPrefs.GetFloat(KScale, WatermarkLayout.DefaultWidth);
            set => PlayerPrefs.SetFloat(KScale, value);
        }

        /// <summary>Requested layout; FrameCompositor resolves it against the Pro entitlement.</summary>
        public static WatermarkLayout Watermark => new WatermarkLayout { Corner = WatermarkCorner, Width = WatermarkWidth };

        /// <summary>Options for the next match. Highlights-only unless creator mode is on.</summary>
        public static MatchRecorderOptions MatchOptions => new MatchRecorderOptions
        {
            CreatorMode = CreatorMode,
            Hud = CreatorMode ? Hud : HudCapture.Full,
            Audio = CreatorMode ? Audio : CreatorAudio.Game,
        };
    }
}
