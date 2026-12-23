using System;
using System.Collections;
using UnityEngine;
#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace Roomfire.Recording
{
    /// <summary>
    /// A recorded video as the phone's decoder gives it: one picture at a time, off the main thread. Times are
    /// microseconds from the video's first picture.
    /// </summary>
    public interface IVideoSource : IDisposable
    {
        /// <summary><see cref="VideoReader.Working"/> until the file is open, and after each request until it is answered.</summary>
        int State { get; }
        long Length { get; }
        /// <summary>The picture at hand: when it is due, its size, and where it lies as an encoder gets it (NV12, top row first). Good until the next request.</summary>
        long Time { get; }
        int Width { get; }
        int Height { get; }
        IntPtr Picture { get; }
        /// <summary>Asks for the picture after the one at hand.</summary>
        void Next();
        /// <summary>Asks for the picture that a player shows at a time: the last one that is not later, or the first there is.</summary>
        void Seek(long micros);
    }

    /// <summary>
    /// Reads the game's own videos back, for their other versions and the recap: it brings the very picture it is asked
    /// for, however long the phone takes. Unity's VideoPlayer is made to play, and stepped from picture to picture it gave
    /// up on a slow phone (DECISIONS 179). The decoders are AVAssetReader (RoomfireVideo.mm) and MediaCodec (VideoReader.java).
    /// </summary>
    public sealed class VideoReader : IDisposable
    {
        public const int Working = 0, Ready = 1, End = 2, Failed = -1;
        private const int FromVideo = 3; // the pass of ClipComposite.shader

        private static readonly int ChromaId = Shader.PropertyToID("_Chroma");

        /// <summary>Set by tests, which have no phone.</summary>
        public static Func<string, IVideoSource> Stand;

        private IVideoSource _source;
        private readonly Material _material;
        private Texture2D _luma, _chroma;

        public VideoReader(string path)
        {
            _source = Open(path);
            _material = new Material(Resources.Load<Shader>("Shaders/ClipComposite")) { hideFlags = HideFlags.HideAndDontSave };
        }

        /// <summary>What became of the last request: <see cref="Ready"/>, <see cref="End"/> (the video has no more pictures) or <see cref="Failed"/>.</summary>
        public int State => _source == null ? Failed : _source.State;
        /// <summary>The picture at hand, as the screen showed it.</summary>
        public RenderTexture Picture { get; private set; }
        /// <summary>When it is due (s from the video's first one).</summary>
        public double Time { get; private set; }
        public double Length => _source == null ? 0 : _source.Length / 1e6;

        /// <summary>Waits until the file is open; the first picture has to be asked for.</summary>
        public IEnumerator Opening()
        {
            while (State == Working) yield return null;
        }

        /// <summary>Brings the picture after the one at hand.</summary>
        public IEnumerator Next()
        {
            _source?.Next();
            return Arrival();
        }

        /// <summary>Brings the picture that a player shows at a time (s): the last one that is not later, or the first there is.</summary>
        public IEnumerator Seek(double seconds)
        {
            _source?.Seek((long)(seconds * 1e6));
            return Arrival();
        }

        private IEnumerator Arrival()
        {
            while (State == Working) yield return null;
            if (State != Ready) yield break;
            int w = _source.Width, h = _source.Height;
            if (_luma == null || _luma.width != w || _luma.height != h)
            {
                Clear();
                _luma = new Texture2D(w, h, TextureFormat.R8, false, true) { name = "VideoLuma", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                _chroma = new Texture2D(w / 2, h / 2, TextureFormat.RG16, false, true) { name = "VideoChroma", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                Picture = ClipExport.Frame("VideoPicture", w, h);
            }
            _luma.LoadRawTextureData(_source.Picture, w * h);
            _luma.Apply(false);
            _chroma.LoadRawTextureData(IntPtr.Add(_source.Picture, w * h), w * h / 2);
            _chroma.Apply(false);
            _material.SetTexture(ChromaId, _chroma);
            Graphics.Blit(_luma, Picture, _material, FromVideo);
            Time = _source.Time / 1e6;
        }

        private void Clear()
        {
            if (_luma != null) UnityEngine.Object.Destroy(_luma);
            if (_chroma != null) UnityEngine.Object.Destroy(_chroma);
            if (Picture == null) return;
            Picture.Release();
            UnityEngine.Object.Destroy(Picture);
            Picture = null;
        }

        public void Dispose()
        {
            _source?.Dispose();
            _source = null;
            Clear();
            UnityEngine.Object.Destroy(_material);
        }

        private static IVideoSource Open(string path)
        {
            if (Stand != null) return Stand(path);
#if (UNITY_IOS || UNITY_ANDROID) && !UNITY_EDITOR
            return new Phone(path);
#else
            return null;
#endif
        }

#if UNITY_IOS && !UNITY_EDITOR
        private sealed class Phone : IVideoSource
        {
            private readonly IntPtr _video;
            public Phone(string path) { _video = RoomfireVideo_Open(path); }
            public int State => RoomfireVideo_State(_video);
            public long Length => RoomfireVideo_Length(_video);
            public long Time => RoomfireVideo_Time(_video);
            public int Width => RoomfireVideo_Width(_video);
            public int Height => RoomfireVideo_Height(_video);
            public IntPtr Picture => RoomfireVideo_Picture(_video);
            public void Next() => RoomfireVideo_Next(_video);
            public void Seek(long micros) => RoomfireVideo_Seek(_video, micros);
            public void Dispose() => RoomfireVideo_Close(_video);

            [DllImport("__Internal")] private static extern IntPtr RoomfireVideo_Open(string path);
            [DllImport("__Internal")] private static extern int RoomfireVideo_State(IntPtr video);
            [DllImport("__Internal")] private static extern long RoomfireVideo_Length(IntPtr video);
            [DllImport("__Internal")] private static extern long RoomfireVideo_Time(IntPtr video);
            [DllImport("__Internal")] private static extern int RoomfireVideo_Width(IntPtr video);
            [DllImport("__Internal")] private static extern int RoomfireVideo_Height(IntPtr video);
            [DllImport("__Internal")] private static extern IntPtr RoomfireVideo_Picture(IntPtr video);
            [DllImport("__Internal")] private static extern void RoomfireVideo_Next(IntPtr video);
            [DllImport("__Internal")] private static extern void RoomfireVideo_Seek(IntPtr video, long micros);
            [DllImport("__Internal")] private static extern void RoomfireVideo_Close(IntPtr video);
        }
#elif UNITY_ANDROID && !UNITY_EDITOR
        private sealed class Phone : IVideoSource
        {
            private readonly AndroidJavaObject _video;
            public Phone(string path) { _video = new AndroidJavaObject("com.pocketarcade.roomfire.VideoReader", path); }
            public int State => _video.Call<int>("state");
            public long Length => _video.Call<long>("length");
            public long Time => _video.Call<long>("time");
            public int Width => _video.Call<int>("width");
            public int Height => _video.Call<int>("height");

            /// <summary>The buffer is the Java object's own, and stays where it is for as long as that lives.</summary>
            public unsafe IntPtr Picture
            {
                get
                {
                    using var buffer = _video.Call<AndroidJavaObject>("picture");
                    return (IntPtr)AndroidJNI.GetDirectBufferAddress(buffer.GetRawObject());
                }
            }

            public void Next() => _video.Call("next");
            public void Seek(long micros) => _video.Call("seek", micros);

            public void Dispose()
            {
                _video.Call("close");
                _video.Dispose();
            }
        }
#endif
    }
}
