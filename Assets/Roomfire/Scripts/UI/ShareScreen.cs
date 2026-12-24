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
    /// left (progress while the recap renders, then a looping preview), the switches and the direct
    /// buttons on the right (TikTok, Reels, Stories, WhatsApp, Save, system sheet). Videos are 16:9;
    /// TikTok, Reels and Stories always get the 9:16 cut, and VERTICAL 9:16 makes the other buttons
    /// send it too. BLUR FACES makes all of them send a copy with the faces covered (spec §8). Each
    /// version is made when it is first asked for (<see cref="IClipVersions"/>) and shown before it is sent.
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
        private VisualElement _root, _rendering, _preview, _targets, _progressFill, _options;
        private Image _video;
        private Label _title, _status, _percent, _note;
        private Button _raw, _vertical, _blur;
        private VideoPlayer _player;
        /// <summary>What the player draws into, and what stands there until it has a picture (<see cref="Still"/>).</summary>
        private RenderTexture _previewRt, _stillRt;
        private Texture _still;
        private bool _hasPicture;
        private string _path, _rawPath;
        /// <summary>The versions made so far: 16:9 and 9:16, each as it is and with blurred faces.</summary>
        private readonly string[] _files = new string[4];
        private IClipVersions _versions;
        private bool _making;
        /// <summary>What to say once the video that is being saved is in the gallery; null when none is.</summary>
        private string _saved;
        private ClipVersion _shown;
        private int _shownPercent = -1;

        /// <summary>What a phone's owner calls the place their videos are in.</summary>
        private static string Gallery => Application.platform == RuntimePlatform.IPhonePlayer ? "Photos" : "your gallery";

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
            _title = root.Q<Label>("share-title");
            _status = root.Q<Label>("share-status");
            _percent = root.Q<Label>("share-percent");
            _note = root.Q<Label>("share-note");
            _raw = root.Q<Button>("share-raw");
            _options = root.Q("share-options");
            _vertical = root.Q<Button>("share-vertical");
            _blur = root.Q<Button>("share-blur");
            _vertical.clicked += () => With(new ClipVersion(_shown.Aspect == ClipAspect.Vertical ? ClipAspect.Landscape : ClipAspect.Vertical, _shown.BlurFaces), null);
            _blur.clicked += () => With(new ClipVersion(_shown.Aspect, !_shown.BlurFaces), null);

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
                Save(_rawPath, "Full match saved to " + Gallery + (_shown.BlurFaces ? ", faces not blurred" : ""));
            };

            // Fit the preview's shape into whatever space the layout gives it.
            _preview.RegisterCallback<GeometryChangedEvent>(e => FitPreview(e.newRect.width, e.newRect.height));

            _player = gameObject.AddComponent<VideoPlayer>();
            _player.playOnAwake = false;
            _player.isLooping = true;
            _player.renderMode = VideoRenderMode.RenderTexture;
            _player.audioOutputMode = VideoAudioOutputMode.Direct;
            _player.source = VideoSource.Url;
            _player.frameReady += (p, frame) =>
            {
                if (frame < 1) return; // it announces the first one while its texture is still black
                p.sendFrameReadyEvents = false;
                _hasPicture = true;
            };

            _root.AddToClassList("rf-hidden");
        }

        private void Bind(string name, ShareTarget target)
        {
            var b = _doc.rootVisualElement.Q<Button>(name);
            b.userData = target;
            b.clicked += () =>
            {
                // Vertical platforms crop a wide video badly: they always get the 9:16 cut.
                bool tall = _versions != null && WantsVertical(target);
                With(tall ? new ClipVersion(ClipAspect.Vertical, _shown.BlurFaces) : _shown, p =>
                {
                    if (target == ShareTarget.Save) Save(p, "Saved to " + Gallery);
                    else
                    {
                        ShareService.Share(p, target);
                        _saved = ""; // the other app speaks for itself; only a video that could not be handed over is worth a word
                    }
                });
            };
        }

        private void Save(string path, string saved)
        {
            ShareService.SaveToGallery(path);
            _saved = saved;
            _note.text = "Saving...";
        }

        private void Update()
        {
            if (_hasPicture) _video.image = _previewRt; // a frame after it came, so it is drawn by now
            _hasPicture = false;
            if (_saved == null) return;
            var state = ShareService.Saving;
            if (state == SaveState.Working) return;
            _note.text = state == SaveState.Saved ? _saved : state == SaveState.NotAllowed ? "Allow Photos in Settings to save" : "Could not be saved";
            _saved = null;
        }

        private static bool WantsVertical(ShareTarget t) =>
            t == ShareTarget.TikTok || t == ShareTarget.InstagramReels || t == ShareTarget.InstagramStories;

        private static int Index(ClipVersion v) => (v.Aspect == ClipAspect.Vertical ? 2 : 0) + (v.BlurFaces ? 1 : 0);

        /// <summary>
        /// Shows a version, making it first (with progress where the preview is) if needed, then runs then with
        /// its file. One with blurred faces is not sent as soon as it is made: the player looks at it first.
        /// </summary>
        private void With(ClipVersion version, Action<string> then)
        {
            if (string.IsNullOrEmpty(_path) || _making) return;
            string file = _files[Index(version)];
            if (file != null)
            {
                if (Index(version) != Index(_shown)) Show(version);
                then?.Invoke(file);
                return;
            }
            if (_versions == null) return;
            _making = true;
            _player.Stop();
            _status.text = version.BlurFaces ? "BLURRING FACES" : "MAKING THE 9:16 VERSION";
            _shownPercent = -1;
            SetProgress(0f);
            _rendering.RemoveFromClassList("rf-hidden");
            _preview.AddToClassList("rf-hidden");
            _note.text = "";
            _versions.Make(version, SetProgress, path =>
            {
                Made();
                _files[Index(version)] = path;
                Show(version);
                if (!version.BlurFaces) then?.Invoke(path);
                else if (_versions.FacesFound == 0) _note.text = "No faces found in this video";
                else _note.text = then == null ? "Check the preview: a face can be missed" : "Check the preview, then tap again to send it";
            }, message =>
            {
                Made();
                Show(_shown);
                _note.text = message;
            });
        }

        private void Made()
        {
            _making = false;
            _rendering.AddToClassList("rf-hidden");
            _preview.RemoveFromClassList("rf-hidden");
        }

        /// <summary>Previews a version that has been made; the buttons send the one shown.</summary>
        private void Show(ClipVersion version)
        {
            _shown = version;
            _note.text = "";
            bool tall = version.Aspect == ClipAspect.Vertical;
            _vertical.EnableInClassList("rf-share__option--on", tall);
            _blur.EnableInClassList("rf-share__option--on", version.BlurFaces);
            int w = tall ? PreviewShort : PreviewLong, h = tall ? PreviewLong : PreviewShort;
            if (_previewRt == null || _previewRt.width != w)
            {
                _player.targetTexture = null;
                Clear();
                _previewRt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32) { name = "ROOMFIRE Share Preview" };
                _stillRt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32) { name = "ROOMFIRE Share Still" };
                _previewRt.Create();
                _stillRt.Create();
            }
            _player.targetTexture = _previewRt;
            _player.url = "file://" + _files[Index(version)];
            FitPreview(_preview.layout.width, _preview.layout.height);
            Still();
            if (IsOpen && !_making) _player.Play();
        }

        /// <summary>
        /// Until the player has the video's first picture, which takes a slow phone a while and is black before, the preview
        /// shows the last one that was filmed, and never what an earlier video left there. With faces to blur it stays
        /// black instead.
        /// </summary>
        private void Still()
        {
            bool any = _still != null && !_shown.BlurFaces;
            float part = any && _shown.Aspect == ClipAspect.Vertical ? Mathf.Min(1f, 9f * _still.height / (16f * _still.width)) : 1f;
            Graphics.Blit(any ? _still : Texture2D.blackTexture, _stillRt, new Vector2(part, 1f), new Vector2((1f - part) * 0.5f, 0f));
            _video.image = _stillRt;
            _hasPicture = false;
            _player.sendFrameReadyEvents = true;
        }

        private void FitPreview(float boxW, float boxH)
        {
            if (float.IsNaN(boxW) || float.IsNaN(boxH) || boxW <= 0f || boxH <= 0f) return;
            float aspect = _shown.Aspect == ClipAspect.Vertical ? 9f / 16f : 16f / 9f;
            float w = Mathf.Min(boxW, boxH * aspect);
            _video.style.width = w;
            _video.style.height = w / aspect;
        }

        /// <summary>Puts the screen in the "building" state; call SetProgress, then SetVideo or SetFailure.</summary>
        public void SetRendering()
        {
            CancelMaking();
            _player.Stop();
            _path = null;
            _shownPercent = -1;
            SetProgress(0f);
            _title.text = "MATCH RECAP";
            _status.text = "BUILDING YOUR RECAP";
            _rendering.RemoveFromClassList("rf-hidden");
            _preview.AddToClassList("rf-hidden");
            _targets.AddToClassList("rf-hidden");
            _options.AddToClassList("rf-hidden");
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
            CancelMaking();
            _player.Stop();
            _path = null;
            _status.text = message;
            _percent.text = "";
            _rendering.RemoveFromClassList("rf-hidden");
            _preview.AddToClassList("rf-hidden");
            _targets.AddToClassList("rf-hidden");
            _options.AddToClassList("rf-hidden");
        }

        /// <summary>Opens straight onto a finished video (a Cam Mode clip); still is a picture out of it, for while it loads.</summary>
        public void ShowVideo(string path, string rawMatchPath = null, IClipVersions versions = null, Texture still = null)
        {
            _title.text = "YOUR CLIP";
            SetVideo(path, rawMatchPath, versions, still);
            Open();
        }

        /// <summary>
        /// The finished 16:9 video, played when the screen is open. rawMatchPath (creator mode) adds
        /// SAVE FULL MATCH; versions makes the others on request (null: neither switch, and the vertical
        /// platforms get the 16:9 file).
        /// </summary>
        public void SetVideo(string path, string rawMatchPath = null, IClipVersions versions = null, Texture still = null)
        {
            CancelMaking();
            _still = still;
            _path = path;
            _rawPath = rawMatchPath;
            Array.Clear(_files, 0, _files.Length);
            _files[0] = path;
            _versions = versions;
            _rendering.AddToClassList("rf-hidden");
            _preview.RemoveFromClassList("rf-hidden");
            _targets.RemoveFromClassList("rf-hidden");
            _raw.EnableInClassList("rf-hidden", string.IsNullOrEmpty(rawMatchPath));

            int shown = 0;
            foreach (var child in _targets.Children())
                if (child.userData is ShareTarget t)
                {
                    bool there = ShareService.IsAvailable(t);
                    child.EnableInClassList("rf-hidden", !there);
                    if (there) shown++;
                }
            _targets.EnableInClassList("rf-share__targets--pairs", shown == 4);

            _options.EnableInClassList("rf-hidden", versions == null);
            _blur.EnableInClassList("rf-hidden", !FaceFinder.Available);
            Show(new ClipVersion(ClipAspect.Landscape, false));
        }

        private void CancelMaking()
        {
            if (_making) _versions?.Cancel();
            _making = false;
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;
            if (_making)
            {
                CancelMaking();
                Made();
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
            if (string.IsNullOrEmpty(_path)) return;
            Still(); // again, as the player starts over
            _player.Play();
        }

        private void Clear()
        {
            if (_previewRt != null) { _previewRt.Release(); Destroy(_previewRt); }
            if (_stillRt != null) { _stillRt.Release(); Destroy(_stillRt); }
        }

        private void OnDestroy() => Clear();
    }
}
