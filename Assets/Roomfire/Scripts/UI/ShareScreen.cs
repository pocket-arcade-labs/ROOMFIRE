using System;
using Roomfire.Core;
using Roomfire.Recording;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.Video;

namespace Roomfire.UI
{
    /// <summary>
    /// Post-match / post-clip share screen (spec §11.1), laid out for landscape: the video on the
    /// left (progress while the recap renders, then a looping preview), the format and the direct
    /// buttons on the right (TikTok, Reels, Stories, WhatsApp, Save, system sheet). Videos are 16:9;
    /// TikTok, Reels and Stories always get the 9:16 cut, made on the first request
    /// (<see cref="IVerticalCut"/>), and the format switch picks which file the other buttons send.
    /// Buttons for apps that are not installed are hidden; MORE (system sheet) is always there.
    /// The Set methods change what the screen shows without opening it, so a match recap can build
    /// behind the results; <see cref="Open"/> shows it, and the preview plays only while open.
    /// </summary>
    public sealed class ShareScreen : MonoBehaviour
    {
        /// <summary>Preview texture, long side in pixels (the panel shows it at about 1100 x 620 units).</summary>
        private const int PreviewLong = 960, PreviewShort = 540;

        private UIDocument _doc;
        private SafeArea _safe;
        private VisualElement _root, _rendering, _preview, _targets, _progressFill, _format;
        private Image _video;
        private Label _status, _percent, _note;
        private Button _raw, _formatWide, _formatTall;
        private VideoPlayer _player;
        private RenderTexture _previewRt;
        private string _path, _rawPath, _tallPath;
        private IVerticalCut _vertical;
        private bool _cutting;
        private ClipAspect _shown = ClipAspect.Landscape;
        private int _shownPercent = -1;

        public bool IsOpen { get; private set; }
        public event Action Closed;

        public void Init(GameConfig config)
        {
            _doc = UiDocuments.Add(this, config.PanelSettings, 10, "UI/ShareScreen"); // above the HUD document
            var root = _doc.rootVisualElement;
            foreach (var s in config.Styles) if (s != null) root.styleSheets.Add(s);
            var own = Roomfire.UI.V2.RfTheme.Sheet("UI/ShareScreen");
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
            _format = root.Q("share-format");
            _formatWide = root.Q<Button>("share-format-wide");
            _formatTall = root.Q<Button>("share-format-tall");
            _formatWide.clicked += () => ShowFormat(ClipAspect.Landscape);
            _formatTall.clicked += () => WithVertical(p => ShowFormat(ClipAspect.Vertical));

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

            // Fit the preview's shape into whatever space the layout gives it.
            _preview.RegisterCallback<GeometryChangedEvent>(e => FitPreview(e.newRect.width, e.newRect.height));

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
                if (string.IsNullOrEmpty(_path) || _cutting) return;
                // Vertical platforms crop a wide video badly: they always get the 9:16 cut.
                if (WantsVertical(target) && _vertical != null)
                {
                    WithVertical(p => ShareService.Share(p, target));
                    return;
                }
                ShareService.Share(_shown == ClipAspect.Vertical && _tallPath != null ? _tallPath : _path, target);
                if (target == ShareTarget.Save) _note.text = "Saved to your gallery";
            };
        }

        private static bool WantsVertical(ShareTarget t) =>
            t == ShareTarget.TikTok || t == ShareTarget.InstagramReels || t == ShareTarget.InstagramStories;

        /// <summary>Runs then with the 9:16 file, making it first (with progress where the preview is) if needed.</summary>
        private void WithVertical(Action<string> then)
        {
            if (_vertical == null || _cutting) return;
            if (_tallPath != null) { then(_tallPath); return; }
            _cutting = true;
            _player.Stop();
            _status.text = "MAKING THE 9:16 VERSION";
            _shownPercent = -1;
            SetProgress(0f);
            _rendering.RemoveFromClassList("rf-hidden");
            _preview.AddToClassList("rf-hidden");
            _note.text = "";
            _vertical.Make(SetProgress, path =>
            {
                _cutting = false;
                _tallPath = path;
                _rendering.AddToClassList("rf-hidden");
                _preview.RemoveFromClassList("rf-hidden");
                ShowFormat(ClipAspect.Vertical);
                then(path);
            }, message =>
            {
                _cutting = false;
                _rendering.AddToClassList("rf-hidden");
                _preview.RemoveFromClassList("rf-hidden");
                _note.text = message;
                ShowFormat(ClipAspect.Landscape);
            });
        }

        /// <summary>Previews the 16:9 file or the 9:16 cut; the other buttons send the one shown.</summary>
        private void ShowFormat(ClipAspect aspect)
        {
            if (aspect == ClipAspect.Vertical && _tallPath == null) aspect = ClipAspect.Landscape;
            _shown = aspect;
            _formatWide.EnableInClassList("rf-share__format-option--on", aspect == ClipAspect.Landscape);
            _formatTall.EnableInClassList("rf-share__format-option--on", aspect == ClipAspect.Vertical);
            bool tall = aspect == ClipAspect.Vertical;
            int w = tall ? PreviewShort : PreviewLong, h = tall ? PreviewLong : PreviewShort;
            if (_previewRt == null || _previewRt.width != w)
            {
                _player.targetTexture = null;
                if (_previewRt != null) { _previewRt.Release(); Destroy(_previewRt); }
                _previewRt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32) { name = "ROOMFIRE Share Preview" };
                _previewRt.Create();
            }
            _player.targetTexture = _previewRt;
            _video.image = _previewRt;
            _player.url = "file://" + (tall ? _tallPath : _path);
            FitPreview(_preview.layout.width, _preview.layout.height);
            if (IsOpen && !_cutting) _player.Play();
        }

        private void FitPreview(float boxW, float boxH)
        {
            if (float.IsNaN(boxW) || float.IsNaN(boxH) || boxW <= 0f || boxH <= 0f) return;
            float aspect = _shown == ClipAspect.Vertical ? 9f / 16f : 16f / 9f;
            float w = Mathf.Min(boxW, boxH * aspect);
            _video.style.width = w;
            _video.style.height = w / aspect;
        }

        /// <summary>Puts the screen in the "building" state; call SetProgress, then SetVideo or SetFailure.</summary>
        public void SetRendering()
        {
            CancelCut();
            _player.Stop();
            _path = null;
            _shownPercent = -1;
            SetProgress(0f);
            _status.text = "BUILDING YOUR RECAP";
            _rendering.RemoveFromClassList("rf-hidden");
            _preview.AddToClassList("rf-hidden");
            _targets.AddToClassList("rf-hidden");
            _format.AddToClassList("rf-hidden");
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
            CancelCut();
            _player.Stop();
            _path = null;
            _status.text = message;
            _percent.text = "";
            _rendering.RemoveFromClassList("rf-hidden");
            _preview.AddToClassList("rf-hidden");
            _targets.AddToClassList("rf-hidden");
            _format.AddToClassList("rf-hidden");
        }

        /// <summary>Opens straight onto a finished video (a Cam Mode clip).</summary>
        public void ShowVideo(string path, string rawMatchPath = null, IVerticalCut vertical = null)
        {
            SetVideo(path, rawMatchPath, vertical);
            Open();
        }

        /// <summary>
        /// The finished 16:9 video, played when the screen is open. rawMatchPath (creator mode) adds
        /// SAVE FULL MATCH; vertical makes the 9:16 version on request (null: no format switch, and
        /// the vertical platforms get the 16:9 file).
        /// </summary>
        public void SetVideo(string path, string rawMatchPath = null, IVerticalCut vertical = null)
        {
            CancelCut();
            _path = path;
            _rawPath = rawMatchPath;
            _tallPath = null;
            _vertical = vertical;
            _note.text = "";
            _rendering.AddToClassList("rf-hidden");
            _preview.RemoveFromClassList("rf-hidden");
            _targets.RemoveFromClassList("rf-hidden");
            _raw.EnableInClassList("rf-hidden", string.IsNullOrEmpty(rawMatchPath));

            foreach (var child in _targets.Children())
                if (child.userData is ShareTarget t)
                    child.EnableInClassList("rf-hidden", !ShareService.IsAvailable(t));

            _format.EnableInClassList("rf-hidden", vertical == null);
            ShowFormat(ClipAspect.Landscape);
        }

        private void CancelCut()
        {
            if (_cutting) _vertical?.Cancel();
            _cutting = false;
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            if (_cutting)
            {
                CancelCut();
                _rendering.AddToClassList("rf-hidden");
                _preview.RemoveFromClassList("rf-hidden");
            }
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
