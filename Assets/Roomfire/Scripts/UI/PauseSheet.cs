using System;
using Roomfire.UI.V2;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI
{
    /// <summary>What the pause sheet offers in the current mode.</summary>
    public struct PauseOptions
    {
        /// <summary>One line under PAUSED (for example that a multiplayer match keeps running), or null.</summary>
        public string Note;
        /// <summary>Label of the re-anchor button; null hides it (only multiplayer shares an origin).</summary>
        public string ReanchorLabel;
        /// <summary>The host can let a friend in while the match runs: offer the join code.</summary>
        public bool JoinCode;
        /// <summary>Question on the confirmation page, such as LEAVE THE MATCH?</summary>
        public string LeaveTitle;
        /// <summary>What leaving costs, shown under the question (the host is told the room closes), or null.</summary>
        public string LeaveText;
    }

    /// <summary>
    /// In-match pause sheet opened by MENU: RESUME, RE-ANCHOR (multiplayer, spec §5.1), COLOURS,
    /// which steps through the colour-blind presets (<see cref="ColorScheme"/>) and shows the change
    /// at once, and LEAVE, which asks again on a second page before anything is lost, so no single
    /// touch ends a match.
    /// The view only: <see cref="GameRoot"/> decides what pausing means in each mode.
    /// </summary>
    public sealed class PauseSheet : MonoBehaviour
    {
        private UIDocument _doc;
        private SafeArea _safe;
        private VisualElement _pause, _main, _confirm;
        private Label _note, _confirmTitle, _confirmText;
        private Button _reanchor, _palette;

        public bool IsOpen { get; private set; }

        private MenuView _menu;
        /// <summary>Shows the pause on the v2 menus; this document's own sheet stays as the fallback.</summary>
        public void UseMenu(MenuView menu)
        {
            _menu = menu;
            menu.Menu.ResumeRequested += Close;
            menu.Menu.ReanchorRequested += () => { Close(); ReanchorRequested?.Invoke(); };
            menu.Menu.LeaveMatchRequested += () => { Close(); LeaveConfirmed?.Invoke(); };
        }

        /// <summary>The sheet closed, whichever way (resume, re-anchor, leave or <see cref="Close"/>).</summary>
        public event Action Closed;
        public event Action ReanchorRequested;
        /// <summary>LEAVE was confirmed on the second page.</summary>
        public event Action LeaveConfirmed;

        public void Init(GameConfig config)
        {
            _doc = UiDocuments.Add(this, config.PanelSettings, 8, "UI/PauseSheet"); // above the PvE (5) and multiplayer (6) overlays, under the share screen (10)
            var root = _doc.rootVisualElement;
            foreach (var s in config.Styles) if (s != null) root.styleSheets.Add(s);
            var own = Roomfire.UI.V2.RfTheme.Sheet("UI/PauseSheet");
            if (own != null) root.styleSheets.Add(own);
            _safe = SafeArea.Attach(_doc);
            ColorScheme.Attach(root);

            _pause = root.Q("pause");
            _main = root.Q("pause-main");
            _confirm = root.Q("pause-confirm");
            _note = root.Q<Label>("pause-note");
            _confirmTitle = root.Q<Label>("pause-confirm-title");
            _confirmText = root.Q<Label>("pause-confirm-text");
            _reanchor = root.Q<Button>("pause-reanchor");
            _palette = root.Q<Button>("pause-palette");

            root.Q<Button>("pause-resume").clicked += Close;
            _reanchor.clicked += () =>
            {
                Close();
                ReanchorRequested?.Invoke();
            };
            _palette.clicked += () =>
            {
                ColorScheme.CyclePreset();
                ShowPalette();
            };
            root.Q<Button>("pause-leave").clicked += () => ShowPage(confirm: true);
            root.Q<Button>("pause-confirm-cancel").clicked += () => ShowPage(confirm: false);
            root.Q<Button>("pause-confirm-leave").clicked += () =>
            {
                Close();
                LeaveConfirmed?.Invoke();
            };
            // A tap on the dimmed space beside the sheet resumes, like RESUME.
            root.RegisterCallback<ClickEvent>(e => { if (e.target == _pause || e.target == root) Close(); });
        }

        public void Open(in PauseOptions options)
        {
            if (_menu != null)
            {
                var s = _menu.Menu.State;
                s.PauseNote = options.Note;
                s.ReanchorLabel = options.ReanchorLabel;
                s.PauseJoinCode = options.JoinCode;
                s.LeaveTitle = options.LeaveTitle;
                s.LeaveText = options.LeaveText;
                if (_menu.TryShow(RfMenu.Pause))
                {
                    IsOpen = true;
                    return;
                }
            }
            SetText(_note, options.Note);
            _reanchor.EnableInClassList("rf-hidden", string.IsNullOrEmpty(options.ReanchorLabel));
            if (!string.IsNullOrEmpty(options.ReanchorLabel)) _reanchor.text = options.ReanchorLabel;
            _confirmTitle.text = options.LeaveTitle;
            SetText(_confirmText, options.LeaveText);
            ShowPalette();
            ShowPage(confirm: false);
            _pause.RemoveFromClassList("rf-hidden");
            _safe.SetBackdrop(SafeArea.BackdropDim);
            IsOpen = true;
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            // Only its own screen: results or Home may already have taken over.
            if (_menu != null && _menu.Menu.Flow == RfMenu.Pause) _menu.Hide();
            _pause.AddToClassList("rf-hidden");
            _safe.SetBackdrop(null);
            Closed?.Invoke();
        }

        private void ShowPage(bool confirm)
        {
            _main.EnableInClassList("rf-hidden", confirm);
            _confirm.EnableInClassList("rf-hidden", !confirm);
        }

        private void ShowPalette() => _palette.text = "COLOURS: " + ColorScheme.NameOf(ColorScheme.Preset);

        private static void SetText(Label label, string text)
        {
            label.text = text ?? "";
            label.EnableInClassList("rf-pause__note--empty", string.IsNullOrEmpty(text));
        }
    }
}
