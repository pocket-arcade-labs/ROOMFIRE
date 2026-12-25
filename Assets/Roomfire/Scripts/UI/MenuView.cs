using System;
using Roomfire.Core;
using Roomfire.Recording;
using Roomfire.UI.V2;
using Roomfire.Weapons;
using UnityEngine;

namespace Roomfire.UI
{
    /// <summary>
    /// The v2 menus in the game: one document over the HUD and the match overlay, the saved settings,
    /// and the switch back to the v1 screens. If the menus throw, they are put away for this run and
    /// <see cref="TryShow"/> answers false, so each caller shows its own v1 screen instead (DECISIONS 125).
    /// </summary>
    public sealed class MenuView : MonoBehaviour
    {
        private const string TextPref = "rf.a11y.textsize", MotionPref = "rf.a11y.reducemotion", VolumePref = "rf.audio.volume", HapticsPref = "rf.haptics",
            RoomPref = "rf.solo.virtualroom", TurnPref = "rf.solo.turnspeed", AimHelpPref = "rf.solo.aimhelp";
        private const float LogoWidth = 430f;

        public RfMenu Menu { get; private set; }
        public bool Ready { get; private set; }
        public bool Showing => Ready && Menu.Visible;
        /// <summary>Fills in what Home shows (name, level, weapon, best wave).</summary>
        public Action<RfMenuState> Profile;

        public void Init(GameConfig config)
        {
            var doc = UiDocuments.Add(this, config.PanelSettings, 7, null); // over the multiplayer overlay (6), under the share screen (10)
            ColorScheme.Attach(doc.rootVisualElement);
            Menu = new RfMenu(doc.rootVisualElement);
            var s = Menu.State;
            RfTheme.FromOs(out var size, out bool still);
            s.TextSize = (UiTextSize)Mathf.Clamp(PlayerPrefs.GetInt(TextPref, (int)size), 0, 2);
            s.ReduceMotion = PlayerPrefs.GetInt(MotionPref, still ? 1 : 0) == 1;
            s.ReduceFlashing = AccessibilitySettings.ReduceFlashing;
            s.Volume = Mathf.Clamp01(PlayerPrefs.GetFloat(VolumePref, 1f));
            s.Haptics = PlayerPrefs.GetInt(HapticsPref, 1) == 1;
            s.Palette = (int)ColorScheme.Preset;
            s.RecordMatches = !RecordingSettings.RecordMatchesAnswered ? -1 : RecordingSettings.RecordMatches ? 1 : 0;
            s.VirtualRoom = PlayerPrefs.GetInt(RoomPref, 0) == 1;
            s.TurnSpeed = Mathf.Clamp(PlayerPrefs.GetInt(TurnPref, 1), 0, 2);
            s.AimHelp = PlayerPrefs.GetInt(AimHelpPref, 1) == 1;
            s.NoVideo = BrowserPage.Is;
            if (s.NoVideo) s.RecordMatches = 0;
            s.FullMatch = RecordingSettings.CreatorMode;
            s.FullMatchScreen = (int)RecordingSettings.Hud;
            s.FullMatchSound = (int)RecordingSettings.Audio;
            AudioListener.volume = s.Volume;
            Haptics.Enabled = s.Haptics;
            Menu.SettingsChanged += Save;
            try
            {
                s.Logo = Roomfire.Recording.LogoRasterizer.Render(Mathf.RoundToInt(LogoWidth * UiScale.Of(Screen.width, Screen.height)));
            }
            catch (Exception e)
            {
                Debug.LogException(e); // the menus work without it
            }
            Ready = true;
        }

        private void Save()
        {
            var s = Menu.State;
            PlayerPrefs.SetInt(TextPref, (int)s.TextSize);
            PlayerPrefs.SetInt(MotionPref, s.ReduceMotion ? 1 : 0);
            PlayerPrefs.SetFloat(VolumePref, s.Volume);
            PlayerPrefs.SetInt(HapticsPref, s.Haptics ? 1 : 0);
            PlayerPrefs.SetInt(RoomPref, s.VirtualRoom ? 1 : 0);
            PlayerPrefs.SetInt(TurnPref, s.TurnSpeed);
            PlayerPrefs.SetInt(AimHelpPref, s.AimHelp ? 1 : 0);
            if (s.RecordMatches >= 0) RecordingSettings.RecordMatches = s.RecordMatches == 1;
            RecordingSettings.CreatorMode = s.FullMatch;
            RecordingSettings.Hud = (HudCapture)s.FullMatchScreen;
            var sound = (CreatorAudio)s.FullMatchSound;
            if (sound != CreatorAudio.Game && RecordingSettings.Audio == CreatorAudio.Game)
                StartCoroutine(MicTap.RequestPermission(TakeMicrophone));
            RecordingSettings.Audio = sound;
            AudioListener.volume = s.Volume;
            Haptics.Enabled = s.Haptics;
            if (AccessibilitySettings.ReduceFlashing != s.ReduceFlashing) AccessibilitySettings.ReduceFlashing = s.ReduceFlashing;
            if ((int)ColorScheme.Preset != s.Palette) ColorScheme.SetPreset((ColorPreset)s.Palette);
        }

        // The phone asks for its microphone when the voice is chosen, and not over the first seconds of a match.
        private void TakeMicrophone(bool allowed)
        {
            if (allowed) return;
            Menu.State.FullMatchSound = (int)CreatorAudio.Game;
            RecordingSettings.Audio = CreatorAudio.Game;
            Menu.Refresh();
            Menu.Toast(RfStrings.Get("settings.sound_no"));
        }

        /// <summary>Shows a menu screen; false when the menus are not available and the caller's own screen should show.</summary>
        public bool TryShow(string id)
        {
            if (!Ready) return false;
            try
            {
                if (id == RfMenu.Home) Profile?.Invoke(Menu.State);
                Menu.Show(id);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Ready = false;
                gameObject.SetActive(false);
                return false;
            }
        }

        public void Hide()
        {
            if (Showing) Menu.Hide();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) PlayerPrefs.Save();
        }
    }
}
