using System;
using Roomfire.Core;
using Unity.Collections;
#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
using Unity.Collections.LowLevel.Unsafe;
#elif UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine;
#endif

namespace Roomfire.Recording
{
    /// <summary>
    /// Finds faces in pictures of a video that is about to be shared. Detection only: where a face is, never
    /// whose. One picture at a time, off the main thread, on the phone.
    /// </summary>
    public interface IFaceFinder : IDisposable
    {
        /// <summary>Starts on a picture (RGBA, top row first); false while the last one is not done.</summary>
        bool Start(NativeArray<byte> rgba, int width, int height);
        /// <summary><see cref="FaceFinder.Working"/>, <see cref="FaceFinder.Failed"/>, or how many faces it wrote to found (fractions of the picture, top-left origin).</summary>
        int Poll(FrameRect[] found);
    }

    /// <summary>The phone's own face detector: Vision on iOS (RoomfireFaces.mm), ML Kit on Android (FaceFinder.java).</summary>
    public static class FaceFinder
    {
        public const int Working = -1, Failed = -2;

        /// <summary>Set by tests, which have no phone.</summary>
        public static Func<IFaceFinder> Stand;

        public static bool Available
        {
            get
            {
                if (Stand != null) return true;
#if UNITY_IOS && !UNITY_EDITOR
                return true;
#elif UNITY_ANDROID && !UNITY_EDITOR
                return MlKit.Present;
#else
                return false;
#endif
            }
        }

        /// <summary>A detector to dispose of after use; null where there is none.</summary>
        public static IFaceFinder Open()
        {
            if (Stand != null) return Stand();
#if UNITY_IOS && !UNITY_EDITOR
            return new Vision();
#elif UNITY_ANDROID && !UNITY_EDITOR
            return MlKit.Present ? new MlKit() : null;
#else
            return null;
#endif
        }

        private static int Read(float[] boxes, int count, FrameRect[] found)
        {
            count = Math.Min(count, Math.Min(found.Length, boxes.Length / 4));
            for (int i = 0; i < count; i++) found[i] = new FrameRect(boxes[i * 4], boxes[i * 4 + 1], boxes[i * 4 + 2], boxes[i * 4 + 3]);
            return count;
        }

#if UNITY_IOS && !UNITY_EDITOR
        private sealed class Vision : IFaceFinder
        {
            private readonly float[] _boxes = new float[32 * 4];

            public unsafe bool Start(NativeArray<byte> rgba, int width, int height) =>
                RoomfireFaces_Start((IntPtr)rgba.GetUnsafeReadOnlyPtr(), width, height) != 0;

            public int Poll(FrameRect[] found)
            {
                int n = RoomfireFaces_Poll(_boxes, _boxes.Length / 4);
                return n <= 0 ? n : Read(_boxes, n, found);
            }

            public void Dispose() { }

            [DllImport("__Internal")] private static extern int RoomfireFaces_Start(IntPtr rgba, int width, int height);
            [DllImport("__Internal")] private static extern int RoomfireFaces_Poll([Out] float[] boxes, int max);
        }
#elif UNITY_ANDROID && !UNITY_EDITOR
        private sealed class MlKit : IFaceFinder
        {
            private const string JavaClass = "com.pocketarcade.roomfire.FaceFinder";
            private static AndroidJavaClass _java;
            private static bool _asked, _present;
            private static readonly jvalue[] Args = new jvalue[3];
            private readonly IntPtr _start;

            public static bool Present
            {
                get
                {
                    if (_asked) return _present;
                    _asked = true;
                    try
                    {
                        _java = new AndroidJavaClass(JavaClass);
                        _present = _java.CallStatic<bool>("available");
                    }
                    catch (Exception e) { Debug.LogWarning("[ROOMFIRE] Face detection unavailable: " + e.Message); }
                    return _present;
                }
            }

            public MlKit() { _start = AndroidJNI.GetStaticMethodID(_java.GetRawClass(), "start", "(Ljava/nio/ByteBuffer;II)Z"); }

            /// <summary>The picture goes over as a direct buffer, which Java copies before it returns.</summary>
            public bool Start(NativeArray<byte> rgba, int width, int height)
            {
                var buffer = AndroidJNI.NewDirectByteBuffer(rgba);
                Args[0].l = buffer; Args[1].i = width; Args[2].i = height;
                bool ok = AndroidJNI.CallStaticBooleanMethod(_java.GetRawClass(), _start, Args);
                AndroidJNI.DeleteLocalRef(buffer);
                return ok;
            }

            public int Poll(FrameRect[] found)
            {
                int n = _java.CallStatic<int>("poll");
                return n <= 0 ? n : Read(_java.CallStatic<float[]>("boxes"), n, found);
            }

            public void Dispose() => _java.CallStatic("close");
        }
#endif
    }
}
