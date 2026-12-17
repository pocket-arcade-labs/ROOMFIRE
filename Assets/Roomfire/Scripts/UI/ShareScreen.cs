using System;
using Roomfire.Recording;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.Video;

namespace Roomfire.UI
{
    /// <summary>
    /// Post-match / post-clip share screen (spec §11.1): progress while the recap renders, then a
    /// looping 9:16 preview with direct buttons (TikTok, Reels, Stories, WhatsApp, Save, system sheet).
    /// Buttons for apps that are not installed are hidden; MORE (system sheet) is always there.
    /// The Set methods change what the screen shows without opening it, so a match recap can build
    /// behind the results; <see cref="Open"/> shows it, and the preview plays only while open.
    /// </summary>
    public sealed class ShareScreen : MonoBehaviour
    {
        private const int PreviewWidth = 540, PreviewHeight = 960;

        private UIDocument _doc;
        private SafeArea _safe;
        private VisualElement _root, _rendering, _preview, _targets, _progressFill;
        private Image _video;
        private Label _status, _percent, _note;
        private Button _raw;
        private VideoPlayer _player;
        private RenderTexture _previewRt;
        private string _path, _rawPath;
        private int _shownPercent = -1;

        public bool IsOpen { get; private set; }
        public event Action Closed;

        public void Init(GameConfig config)
        {
            _doc = gameObject.AddComponent<UIDocument>();
            _doc.panelSettings = config.PanelSettings;
            _doc.sortingOrder = 10; // above the HUD document
            _doc.visualTreeAsset = Resources.Load<VisualTreeAsset>("UI/ShareScreen");
            var root = _doc.rootVisualElement;
            foreach (var s in config.Styles) if (s != null) root.styleSheets.Add(s);
            var own = Resources.Load<StyleSheet>("UI/ShareScreen");
            if (own != null) root.styleSheets.Add(own);
            _safe = SafeArea.Attach(_doc);
            ColorScheme.Attach(root);

            _root = root.Q("share");
            _rendering = root.Q("share-rendering");
            _preview = root.Q("share-preview");
            _targets = root.Q("share-targets");
            _progressFill = root.Q("share-progress-fill");
            _video = root.Q<Image>("share-video");
            _status = root.Q<Label>("share-status");
            _percent = root.Q<Label>("share-percent");
            _note = root.Q<Label>("share-note");
            _raw = root.Q<Button>("share-raw");

            root.Q<Button>("share-close").clicked += Close;
            Bind("share-tiktok", ShareTarget.TikTok);
            Bind("share-reels", ShareTarget.InstagramReels);
            Bind("share-stories", ShareTarget.InstagramStories);
            Bind("share-whatsapp", ShareTarget.WhatsApp);
            Bind("share-save", ShareTarget.Save);
            Bind("share-more", ShareTarget.System);
            _raw.clicked += () =>
            {
                if (string.IsNullOrEmpty(_rawPath)) return;
                ShareService.SaveToGallery(_rawPath);
                _note.text = "Full match saved to your gallery";
            };

            // Keep the preview 9:16 whatever height the layout gives it.
            _video.RegisterCallback<GeometryChangedEvent>(e =>
            {
                float h = e.newRect.height;
                if (h > 0f) _video.style.width = h * 9f / 16f;
            });

            _player = gameObject.AddComponent<VideoPlayer>();
            _player.playOnAwake = false;
            _player.isLooping = true;
            _player.renderMode = VideoRenderMode.RenderTexture;
            _player.audioOutputMode = VideoAudioOutputMode.Direct;
            _player.source = VideoSource.Url;

            _root.AddToClassList("rf-hidden");
        }

        private void Bind(string name, ShareTarget target)
        {
            var b = _doc.rootVisualElement.Q<Button>(name);
            b.userData = target;
            b.clicked += () =>
            {
                if (string.IsNullOrEmpty(_path)) return;
                ShareService.Share(_path, target);
                if (target == ShareTarget.Save) _note.text = "Saved to your gallery";
            };
        }

        /// <summary>Puts the screen in the "building" state; call SetProgress, then SetVideo or SetFailure.</summary>
        public void SetRendering()
        {
            _player.Stop();
            _path = null;
            _shownPercent = -1;
            SetProgress(0f);
            _status.text = "BUILDING YOUR RECAP";
            _rendering.RemoveFromClassList("rf-hidden");
            _preview.AddToClassList("rf-hidden");
            _targets.AddToClassList("rf-hidden");
            _raw.AddToClassList("rf-hidden");
        }

        public void SetProgress(float p)
        {
            int percent = Mathf.Clamp(Mathf.RoundToInt(p * 100f), 0, 100);
            if (percent == _shownPercent) return; // no string churn per frame
            _shownPercent = percent;
            _progressFill.style.width = Length.Percent(percent);
            _percent.text = percent + "%";
        }

        public void SetFailure(string message)
        {
            _player.Stop();
            _path = null;
            _status.text = message;
            _percent.text = "";
            _rendering.RemoveFromClassList("rf-hidden");
            _preview.AddToClassList("rf-hidden");
            _targets.AddToClassList("rf-hidden");
        }

        /// <summary>Opens straight onto a finished video (a Cam Mode clip).</summary>
        public void ShowVideo(string path, string rawMatchPath = null)
        {
            SetVideo(path, rawMatchPath);
            Open();
        }

        /// <summary>The finished video, played when the screen is open. rawMatchPath (creator mode) adds SAVE FULL MATCH.</summary>
        public void SetVideo(string path, string rawMatchPath = null)
        {
            _path = path;
            _rawPath = rawMatchPath;
            _note.text = "";
            _rendering.AddToClassList("rf-hidden");
            _preview.RemoveFromClassList("rf-hidden");
            _targets.RemoveFromClassList("rf-hidden");
            _raw.EnableInClassList("rf-hidden", string.IsNullOrEmpty(rawMatchPath));

            foreach (var child in _targets.Children())
                if (child.userData is ShareTarget t)
                    child.EnableInClassList("rf-hidden", !ShareService.IsAvailable(t));

            if (_previewRt == null)
            {
                _previewRt = new RenderTexture(PreviewWidth, PreviewHeight, 0, RenderTextureFormat.ARGB32) { name = "ROOMFIRE Share Preview" };
                _previewRt.Create();
            }
            _player.targetTexture = _previewRt;
            _video.image = _previewRt;
            _player.url = "file://" + path;
            if (IsOpen) _player.Play();
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            _player.Stop();
            _root.AddToClassList("rf-hidden");
            _safe.SetBackdrop(null);
            Closed?.Invoke();
        }

        /// <summary>Shows the screen in its current state: progress, preview or failure.</summary>
        public void Open()
        {
            if (IsOpen) return;
            IsOpen = true;
            _root.RemoveFromClassList("rf-hidden");
            _safe.SetBackdrop(SafeArea.Backdrop);
            if (!string.IsNullOrEmpty(_path)) _player.Play();
        }

        private void OnDestroy()
        {
            if (_previewRt != null) { _previewRt.Release(); Destroy(_previewRt); }
        }
    }
}
