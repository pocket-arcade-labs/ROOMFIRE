using System;
using Roomfire.CameraRig;
using Roomfire.UI;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Roomfire.Recording
{
    /// <summary>
    /// The game without its buttons, for videos (spec §3, §11.2): the camera, the room, the weapon and the effects as
    /// the last camera leaves them, with the crosshair drawn on as the HUD has it. A phone's screen is wider than a
    /// video, so buttons at its sides would be cut through. One at a time.
    /// </summary>
    public sealed class CleanView : IDisposable
    {
        private readonly HudController _hud;
        private readonly RTHandle _picture;
        private int _taken = CleanCaptureFeature.LastCopiedFrame;

        public CleanView(ArRig rig, HudController hud)
        {
            _hud = hud;
            var eye = rig.WorldCamera;
            _picture = RTHandles.Alloc(eye.pixelWidth, eye.pixelHeight, GraphicsFormat.R8G8B8A8_SRGB,
                                       filterMode: FilterMode.Bilinear, wrapMode: TextureWrapMode.Clamp, name: "CleanCapture");
            CleanCaptureFeature.Target = _picture;
            CleanCaptureFeature.Due = 0;
            CleanCaptureFeature.Source = rig.ViewModelCamera;
        }

        /// <summary>
        /// Call at the end of a frame: hands its picture on. False when it was not kept, because the next one was not
        /// due yet (<see cref="Next"/>).
        /// </summary>
        public bool Take(FrameCompositor into, long ptsMicros)
        {
            if (CleanCaptureFeature.LastCopiedFrame == _taken) return false;
            _taken = CleanCaptureFeature.LastCopiedFrame;
            _hud.ReadCrosshair(out float gap, out float unit, out float hit);
            into.SetCrosshair(gap, unit, hit);
            into.Submit(_picture.rt, false, ptsMicros);
            return true;
        }

        /// <summary>When the next picture is due (Time.realtimeSinceStartupAsDouble): 30 a second are enough for a video.</summary>
        public void Next(double due) => CleanCaptureFeature.Due = due;

        public void Dispose()
        {
            CleanCaptureFeature.Source = null;
            CleanCaptureFeature.Target = null;
            RTHandles.Release(_picture);
        }
    }
}
