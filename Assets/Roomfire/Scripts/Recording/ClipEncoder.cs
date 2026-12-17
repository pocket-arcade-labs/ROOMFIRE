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
        public int AudioSampleRate; // 0 = no audio track
        public int AudioChannels;
        public int AudioBitrate;
    }

    /// <summary>
    /// Thin bridge to the platform encoders (iOS: AVAssetWriter in RoomfireRecorder.mm,
    /// Android: MediaCodec + MediaMuxer in RoomfireRecorder.java). Frames arrive as NV12
    /// (BT.709 video range); audio as interleaved float PCM. Both are copied synchronously, so the
    /// caller may reuse its buffers on return. Encoding runs on native worker threads.
    /// The editor and unsupported platforms get a null encoder that only counts frames.
    /// </summary>
    public static class ClipEncoder
    {
        public static bool IsSupported
        {
            get
            {
#if UNITY_EDITOR
                return false;
#elif UNITY_IOS || UNITY_ANDROID
                return true;
#else
                return false;
#endif
            }
        }

        public static int FramesPushed { get; private set; }
        private static EncoderState _nullState;

        public static bool Begin(string path, EncoderConfig c)
        {
            FramesPushed = 0;
#if UNITY_IOS && !UNITY_EDITOR
            return RoomfireRec_Begin(path, c.Width, c.Height, c.Fps, c.VideoBitrate, c.PreferHevc ? 1 : 0,
                c.AudioSampleRate, c.AudioChannels, c.AudioBitrate) != 0;
#elif UNITY_ANDROID && !UNITY_EDITOR
            return Jni.Begin(path, c);
#else
            _nullState = EncoderState.Recording;
            return true;
#endif
        }

        public static unsafe void PushVideo(NativeArray<byte> nv12, long ptsMicros)
        {
            FramesPushed++;
#if UNITY_IOS && !UNITY_EDITOR
            RoomfireRec_PushVideo((IntPtr)NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(nv12), nv12.Length, ptsMicros);
#elif UNITY_ANDROID && !UNITY_EDITOR
            Jni.PushVideo(nv12, ptsMicros);
#endif
        }

        public static unsafe void PushAudio(float[] interleaved, int sampleCount)
        {
            if (sampleCount <= 0) return;
#if UNITY_IOS && !UNITY_EDITOR
            fixed (float* p = interleaved) RoomfireRec_PushAudio((IntPtr)p, sampleCount);
#elif UNITY_ANDROID && !UNITY_EDITOR
            Jni.PushAudio(interleaved, sampleCount);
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

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern int RoomfireRec_Begin(string path, int w, int h, int fps, int bitrate, int hevc, int sampleRate, int channels, int audioBitrate);
        [DllImport("__Internal")] private static extern void RoomfireRec_PushVideo(IntPtr nv12, int length, long ptsMicros);
        [DllImport("__Internal")] private static extern void RoomfireRec_PushAudio(IntPtr samples, int sampleCount);
        [DllImport("__Internal")] private static extern void RoomfireRec_End();
        [DllImport("__Internal")] private static extern int RoomfireRec_State();
        [DllImport("__Internal")] private static extern int RoomfireRec_HevcSupported();
#endif

#if UNITY_ANDROID && !UNITY_EDITOR
        /// <summary>Raw JNI with cached method ids; frames go through direct ByteBuffers (no managed copies).</summary>
        private static class Jni
        {
            private static IntPtr _class;
            private static IntPtr _begin, _pushVideo, _pushAudio, _end, _state, _hevc;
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
                _begin = AndroidJNI.GetStaticMethodID(_class, "begin", "(Ljava/lang/String;IIIIZIII)Z");
                _pushVideo = AndroidJNI.GetStaticMethodID(_class, "pushVideo", "(Ljava/nio/ByteBuffer;IJ)V");
                _pushAudio = AndroidJNI.GetStaticMethodID(_class, "pushAudio", "(Ljava/nio/ByteBuffer;I)V");
                _end = AndroidJNI.GetStaticMethodID(_class, "end", "()V");
                _state = AndroidJNI.GetStaticMethodID(_class, "state", "()I");
                _hevc = AndroidJNI.GetStaticMethodID(_class, "hevcSupported", "()Z");
                return true;
            }

            public static bool Begin(string path, EncoderConfig c)
            {
                if (!Ensure()) return false;
                var jpath = AndroidJNI.NewStringUTF(path);
                var args = new jvalue[9];
                args[0].l = jpath;
                args[1].i = c.Width; args[2].i = c.Height; args[3].i = c.Fps; args[4].i = c.VideoBitrate;
                args[5].z = c.PreferHevc;
                args[6].i = c.AudioSampleRate; args[7].i = c.AudioChannels; args[8].i = c.AudioBitrate;
                bool ok = AndroidJNI.CallStaticBooleanMethod(_class, _begin, args);
                AndroidJNI.DeleteLocalRef(jpath);
                if (!_audioStage.IsCreated)
                    _audioStage = new NativeArray<float>(48000 * 2, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                return ok;
            }

            public static void PushVideo(NativeArray<byte> nv12, long pts)
            {
                var buf = AndroidJNI.NewDirectByteBuffer(nv12);
                Args3[0].l = buf; Args3[1].i = nv12.Length; Args3[2].j = pts;
                AndroidJNI.CallStaticVoidMethod(_class, _pushVideo, Args3);
                AndroidJNI.DeleteLocalRef(buf);
            }

            public static void PushAudio(float[] samples, int count)
            {
                count = Mathf.Min(count, _audioStage.Length);
                NativeArray<float>.Copy(samples, _audioStage, count);
                var buf = AndroidJNI.NewDirectByteBuffer(_audioStage.Reinterpret<byte>(sizeof(float)));
                Args2[0].l = buf; Args2[1].i = count;
                AndroidJNI.CallStaticVoidMethod(_class, _pushAudio, Args2);
                AndroidJNI.DeleteLocalRef(buf);
            }

            public static void End()
            {
                if (Ensure()) AndroidJNI.CallStaticVoidMethod(_class, _end, Args1);
            }

            public static EncoderState State()
            {
                if (!Ensure()) return EncoderState.Failed;
                return (EncoderState)AndroidJNI.CallStaticIntMethod(_class, _state, Args1);
            }

            public static bool HevcSupported()
            {
                return Ensure() && AndroidJNI.CallStaticBooleanMethod(_class, _hevc, Args1);
            }
        }
#endif
    }
}
