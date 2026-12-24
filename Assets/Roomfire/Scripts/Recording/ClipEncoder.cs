using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace Roomfire.Recording
{
    public enum EncoderState { Idle = 0, Recording = 1, Finishing = 2, Done = 3, Failed = -1 }

    public struct EncoderConfig
    {
        public int Width;
        public int Height;
        public int Fps;
        public int VideoBitrate;
        public bool PreferHevc;
        public int AudioSampleRate; // 0 = no audio
        public int AudioChannels;
        public int AudioBitrate;
        /// <summary>Audio tracks (0..2). Track 0 is game audio; track 1 is the microphone in creator mode.</summary>
        public int AudioTracks;
        /// <summary>0 = one file at the given path; otherwise the path is a prefix and files rotate.</summary>
        public float SegmentSeconds;
        /// <summary>Real time drops frames when the encoder is behind; offline callers poll CanAcceptVideo and WantsAudio.</summary>
        public bool Realtime;
    }

    /// <summary>
    /// Thin bridge to the platform encoders (iOS: AVAssetWriter in RoomfireRecorder.mm,
    /// Android: MediaCodec + MediaMuxer in RoomfireRecorder.java). Frames arrive as NV12
    /// (BT.709 video range) with timestamps in microseconds; audio as interleaved float PCM.
    /// Both are copied synchronously, so callers may reuse their buffers. Encoding runs on native
    /// worker threads. The editor and other platforms get a null encoder that only counts frames.
    /// </summary>
    public static class ClipEncoder
    {
        public static bool IsSupported
        {
            get
            {
#if (UNITY_IOS || UNITY_ANDROID) && !UNITY_EDITOR
                return true;
#else
                return false;
#endif
            }
        }

        public static int FramesPushed { get; private set; }
        private static EncoderState _nullState;
        private static EncoderState _nullConcat;
        private static long _nullFirst = -1, _nullLast = -1;
        private static bool _nullSoundOver;
        /// <summary>Set by tests, which have no phone: are shown what the encoder would get, pictures and sound.</summary>
        public static Action<NativeArray<byte>, long> Stand;
        public static Action<int, float[], int> StandSound;
        /// <summary>The same, for one that wants sound and pictures in turns: whether it takes a picture now, told if the sound is over.</summary>
        public static Func<bool, bool> StandTakes;

        public static string SegmentPath(string prefix, int index) => $"{prefix}_{index:D5}.mp4";

        public static bool Begin(string path, EncoderConfig c)
        {
            FramesPushed = 0;
#if UNITY_IOS && !UNITY_EDITOR
            return RoomfireRec_Begin(path, c.Width, c.Height, c.Fps, c.VideoBitrate, c.PreferHevc ? 1 : 0,
                c.AudioSampleRate, c.AudioChannels, c.AudioBitrate, c.AudioTracks, c.SegmentSeconds, c.Realtime ? 1 : 0) != 0;
#elif UNITY_ANDROID && !UNITY_EDITOR
            return Jni.Begin(path, c);
#else
            _nullState = EncoderState.Recording;
            _nullFirst = _nullLast = -1;
            _nullSoundOver = false;
            return true;
#endif
        }

        public static bool CanAcceptVideo
        {
            get
            {
#if UNITY_IOS && !UNITY_EDITOR
                return RoomfireRec_CanAcceptVideo() != 0;
#elif UNITY_ANDROID && !UNITY_EDITOR
                return Jni.CanAcceptVideo();
#else
                return _nullState == EncoderState.Recording && (StandTakes == null || StandTakes(_nullSoundOver));
#endif
            }
        }

        /// <summary>
        /// Offline, where <see cref="CanAcceptVideo"/> says no: all the sound so far is taken, and before it takes another picture
        /// the encoder may want what is heard after the last one. An iPhone's asks for sound and pictures in turns; without more
        /// sound it would wait for ever. Android's takes both as they come.
        /// </summary>
        public static bool WantsAudio
        {
            get
            {
#if UNITY_IOS && !UNITY_EDITOR
                return RoomfireRec_WantsAudio() != 0;
#elif UNITY_ANDROID && !UNITY_EDITOR
                return false;
#else
                return StandTakes != null && !_nullSoundOver;
#endif
            }
        }

        /// <summary>There is no more sound: the encoder does not wait for any before it takes the pictures that are left.</summary>
        public static void EndAudio()
        {
#if UNITY_IOS && !UNITY_EDITOR
            RoomfireRec_EndAudio();
#elif !UNITY_ANDROID || UNITY_EDITOR
            _nullSoundOver = true;
#endif
        }

        public static unsafe void PushVideo(NativeArray<byte> nv12, long ptsMicros)
        {
            FramesPushed++;
#if UNITY_IOS && !UNITY_EDITOR
            RoomfireRec_PushVideo((IntPtr)NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(nv12), nv12.Length, ptsMicros);
#elif UNITY_ANDROID && !UNITY_EDITOR
            Jni.PushVideo(nv12, ptsMicros);
#else
            if (_nullFirst < 0) _nullFirst = ptsMicros;
            _nullLast = ptsMicros;
            Stand?.Invoke(nv12, ptsMicros);
#endif
        }

        public static unsafe void PushAudio(int track, float[] interleaved, int sampleCount)
        {
            if (sampleCount <= 0) return;
#if UNITY_IOS && !UNITY_EDITOR
            fixed (float* p = interleaved) RoomfireRec_PushAudio(track, (IntPtr)p, sampleCount);
#elif UNITY_ANDROID && !UNITY_EDITOR
            Jni.PushAudio(track, interleaved, sampleCount);
#else
            StandSound?.Invoke(track, interleaved, sampleCount);
#endif
        }

        public static void End()
        {
#if UNITY_IOS && !UNITY_EDITOR
            RoomfireRec_End();
#elif UNITY_ANDROID && !UNITY_EDITOR
            Jni.End();
#else
            _nullState = EncoderState.Done;
#endif
        }

        /// <summary>
        /// True while a session or a concat holds the one native encoder. The match recorder, the
        /// recap renderer and Cam Mode share it, so none may begin while this is true.
        /// </summary>
        public static bool IsBusy =>
            State == EncoderState.Recording || State == EncoderState.Finishing || ConcatState == EncoderState.Recording;

        public static EncoderState State
        {
            get
            {
#if UNITY_IOS && !UNITY_EDITOR
                return (EncoderState)RoomfireRec_State();
#elif UNITY_ANDROID && !UNITY_EDITOR
                return Jni.State();
#else
                return _nullState;
#endif
            }
        }

        public static int SegmentCount
        {
            get
            {
#if UNITY_IOS && !UNITY_EDITOR
                return RoomfireRec_SegmentCount();
#elif UNITY_ANDROID && !UNITY_EDITOR
                return Jni.SegmentCount();
#else
                return _nullFirst >= 0 ? 1 : 0;
#endif
            }
        }

        /// <summary>First and last video timestamps (µs) written to segment i; -1 while unknown or still open.</summary>
        public static void SegmentSpan(int i, out long startMicros, out long endMicros)
        {
#if UNITY_IOS && !UNITY_EDITOR
            startMicros = RoomfireRec_SegmentStart(i);
            endMicros = RoomfireRec_SegmentEnd(i);
#elif UNITY_ANDROID && !UNITY_EDITOR
            Jni.SegmentSpan(i, out startMicros, out endMicros);
#else
            startMicros = _nullFirst;
            endMicros = _nullState == EncoderState.Done ? _nullLast : -1;
#endif
        }

        public static bool HevcSupported
        {
            get
            {
#if UNITY_IOS && !UNITY_EDITOR
                return RoomfireRec_HevcSupported() != 0;
#elif UNITY_ANDROID && !UNITY_EDITOR
                return Jni.HevcSupported();
#else
                return false;
#endif
            }
        }

        /// <summary>Joins .mp4 files losslessly (same encoder settings). Poll ConcatState.</summary>
        public static void Concat(string[] paths, string output)
        {
            string list = string.Join("\n", paths);
#if UNITY_IOS && !UNITY_EDITOR
            RoomfireRec_Concat(list, output);
#elif UNITY_ANDROID && !UNITY_EDITOR
            Jni.Concat(list, output);
#else
            _nullConcat = EncoderState.Done;
#endif
        }

        public static EncoderState ConcatState
        {
            get
            {
#if UNITY_IOS && !UNITY_EDITOR
                return (EncoderState)RoomfireRec_ConcatState();
#elif UNITY_ANDROID && !UNITY_EDITOR
                return Jni.ConcatState();
#else
                return _nullConcat;
#endif
            }
        }

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern int RoomfireRec_Begin(string path, int w, int h, int fps, int bitrate, int hevc,
            int sampleRate, int channels, int audioBitrate, int audioTracks, float segmentSeconds, int realtime);
        [DllImport("__Internal")] private static extern int RoomfireRec_CanAcceptVideo();
        [DllImport("__Internal")] private static extern int RoomfireRec_WantsAudio();
        [DllImport("__Internal")] private static extern void RoomfireRec_EndAudio();
        [DllImport("__Internal")] private static extern void RoomfireRec_PushVideo(IntPtr nv12, int length, long ptsMicros);
        [DllImport("__Internal")] private static extern void RoomfireRec_PushAudio(int track, IntPtr samples, int sampleCount);
        [DllImport("__Internal")] private static extern void RoomfireRec_End();
        [DllImport("__Internal")] private static extern int RoomfireRec_State();
        [DllImport("__Internal")] private static extern int RoomfireRec_SegmentCount();
        [DllImport("__Internal")] private static extern long RoomfireRec_SegmentStart(int i);
        [DllImport("__Internal")] private static extern long RoomfireRec_SegmentEnd(int i);
        [DllImport("__Internal")] private static extern int RoomfireRec_HevcSupported();
        [DllImport("__Internal")] private static extern void RoomfireRec_Concat(string list, string output);
        [DllImport("__Internal")] private static extern int RoomfireRec_ConcatState();
#endif

#if UNITY_ANDROID && !UNITY_EDITOR
        /// <summary>Raw JNI with cached method ids; frames go through direct ByteBuffers (no managed copies).</summary>
        private static class Jni
        {
            private static IntPtr _class;
            private static IntPtr _begin, _canAccept, _pushVideo, _pushAudio, _end, _state, _hevc;
            private static IntPtr _segCount, _segStart, _segEnd, _concat, _concatState;
            private static readonly jvalue[] Args0 = new jvalue[0];
            private static readonly jvalue[] Args1 = new jvalue[1];
            private static readonly jvalue[] Args2 = new jvalue[2];
            private static readonly jvalue[] Args3 = new jvalue[3];
            private static NativeArray<float> _audioStage;

            private static bool Ensure()
            {
                if (_class != IntPtr.Zero) return true;
                var local = AndroidJNI.FindClass("com/pocketarcade/roomfire/RoomfireRecorder");
                if (local == IntPtr.Zero) { AndroidJNI.ExceptionClear(); return false; }
                _class = AndroidJNI.NewGlobalRef(local);
                AndroidJNI.DeleteLocalRef(local);
                _begin = AndroidJNI.GetStaticMethodID(_class, "begin", "(Ljava/lang/String;IIIIZIIIIFZ)Z");
                _canAccept = AndroidJNI.GetStaticMethodID(_class, "canAcceptVideo", "()Z");
                _pushVideo = AndroidJNI.GetStaticMethodID(_class, "pushVideo", "(Ljava/nio/ByteBuffer;IJ)V");
                _pushAudio = AndroidJNI.GetStaticMethodID(_class, "pushAudio", "(ILjava/nio/ByteBuffer;I)V");
                _end = AndroidJNI.GetStaticMethodID(_class, "end", "()V");
                _state = AndroidJNI.GetStaticMethodID(_class, "state", "()I");
                _hevc = AndroidJNI.GetStaticMethodID(_class, "hevcSupported", "()Z");
                _segCount = AndroidJNI.GetStaticMethodID(_class, "segmentCount", "()I");
                _segStart = AndroidJNI.GetStaticMethodID(_class, "segmentStart", "(I)J");
                _segEnd = AndroidJNI.GetStaticMethodID(_class, "segmentEnd", "(I)J");
                _concat = AndroidJNI.GetStaticMethodID(_class, "concat", "(Ljava/lang/String;Ljava/lang/String;)V");
                _concatState = AndroidJNI.GetStaticMethodID(_class, "concatState", "()I");
                return true;
            }

            public static bool Begin(string path, EncoderConfig c)
            {
                if (!Ensure()) return false;
                var jpath = AndroidJNI.NewStringUTF(path);
                var args = new jvalue[12];
                args[0].l = jpath;
                args[1].i = c.Width; args[2].i = c.Height; args[3].i = c.Fps; args[4].i = c.VideoBitrate;
                args[5].z = c.PreferHevc;
                args[6].i = c.AudioSampleRate; args[7].i = c.AudioChannels; args[8].i = c.AudioBitrate;
                args[9].i = c.AudioTracks; args[10].f = c.SegmentSeconds; args[11].z = c.Realtime;
                bool ok = AndroidJNI.CallStaticBooleanMethod(_class, _begin, args);
                AndroidJNI.DeleteLocalRef(jpath);
                if (!_audioStage.IsCreated)
                    _audioStage = new NativeArray<float>(48000 * 2, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                return ok;
            }

            public static bool CanAcceptVideo() => Ensure() && AndroidJNI.CallStaticBooleanMethod(_class, _canAccept, Args0);

            public static void PushVideo(NativeArray<byte> nv12, long pts)
            {
                var buf = AndroidJNI.NewDirectByteBuffer(nv12);
                Args3[0].l = buf; Args3[1].i = nv12.Length; Args3[2].j = pts;
                AndroidJNI.CallStaticVoidMethod(_class, _pushVideo, Args3);
                AndroidJNI.DeleteLocalRef(buf);
            }

            public static void PushAudio(int track, float[] samples, int count)
            {
                count = Mathf.Min(count, _audioStage.Length);
                NativeArray<float>.Copy(samples, _audioStage, count);
                var buf = AndroidJNI.NewDirectByteBuffer(_audioStage.Reinterpret<byte>(sizeof(float)));
                Args3[0].i = track; Args3[1].l = buf; Args3[2].i = count;
                AndroidJNI.CallStaticVoidMethod(_class, _pushAudio, Args3);
                AndroidJNI.DeleteLocalRef(buf);
            }

            public static void End()
            {
                if (Ensure()) AndroidJNI.CallStaticVoidMethod(_class, _end, Args0);
            }

            public static EncoderState State() =>
                Ensure() ? (EncoderState)AndroidJNI.CallStaticIntMethod(_class, _state, Args0) : EncoderState.Failed;

            public static bool HevcSupported() => Ensure() && AndroidJNI.CallStaticBooleanMethod(_class, _hevc, Args0);

            public static int SegmentCount() => Ensure() ? AndroidJNI.CallStaticIntMethod(_class, _segCount, Args0) : 0;

            public static void SegmentSpan(int i, out long start, out long end)
            {
                start = end = -1;
                if (!Ensure()) return;
                Args1[0].i = i;
                start = AndroidJNI.CallStaticLongMethod(_class, _segStart, Args1);
                end = AndroidJNI.CallStaticLongMethod(_class, _segEnd, Args1);
            }

            public static void Concat(string list, string output)
            {
                if (!Ensure()) return;
                var a = AndroidJNI.NewStringUTF(list);
                var b = AndroidJNI.NewStringUTF(output);
                Args2[0].l = a; Args2[1].l = b;
                AndroidJNI.CallStaticVoidMethod(_class, _concat, Args2);
                AndroidJNI.DeleteLocalRef(a);
                AndroidJNI.DeleteLocalRef(b);
            }

            public static EncoderState ConcatState() =>
                Ensure() ? (EncoderState)AndroidJNI.CallStaticIntMethod(_class, _concatState, Args0) : EncoderState.Failed;
        }
#endif
    }
}
