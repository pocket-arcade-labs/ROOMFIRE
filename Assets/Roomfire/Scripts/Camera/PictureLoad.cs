using System.Text;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Roomfire.CameraRig
{
    /// <summary>
    /// Does what <see cref="LoadGovernor"/> says, from what the telemetry measured in the last second: the size in
    /// which the pipeline draws the cameras' picture, and fewer pictures a second close to overheating.
    /// </summary>
    public sealed class PictureLoad : MonoBehaviour
    {
        private readonly LoadGovernor _governor = new LoadGovernor();
        private static readonly StringBuilder Log = new StringBuilder();
        private ArRig _rig;

        /// <summary>Every change of this run, for the telemetry's export.</summary>
        public static string Changes => Log.ToString();

        public void Init(ArRig rig)
        {
            _rig = rig;
            Log.Length = 0;
            rig.Telemetry.SecondPassed += OnSecond;
        }

        private void OnSecond(TelemetrySample s)
        {
            // The app's virtual room is played without a session as well. (In the editor, without AR, nothing is made smaller.)
            bool playing = (_rig.SessionStarted || BrowserPage.Is || (_rig.IsAr && _rig.InVirtualRoom)) && Roomfire.BootDiagnostics.GameHudIsShowing;
            // A browser draws as often as its screen does and is asked for no number: 60 is what the game wants.
            float asked = s.TargetFps > 0f ? s.TargetFps : 60f;
            if (!_governor.Second(DeviceThermal.Heat(s.Thermal), playing, s.Fps, s.GpuMs, asked)) return;
            Draw(_governor.Size, _governor.FewerPictures ? LoadGovernor.CoolFps : 0);
            string line = PerfTelemetry.F(s.Time, "0") + " s " + _governor.Why + ": size " + PerfTelemetry.F(_governor.Size, "0.00") +
                          (_governor.FewerPictures ? ", " + LoadGovernor.CoolFps + " a second" : "") + " (was " + PerfTelemetry.F(s.Fps, "0") +
                          " a second, GPU " + PerfTelemetry.F(s.GpuMs, "0.0") + " ms, thermal " + PerfTelemetry.F(s.Thermal, "0") + ")";
            Log.Append(Log.Length > 0 ? "; " : "").Append(line);
            Debug.Log("[ROOMFIRE] Picture at " + line);
        }

        /// <summary>The picture's width and height as a share of the screen's, and at most so many a second (0: as many as asked for).</summary>
        public void Draw(float size, int fps)
        {
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp) urp.renderScale = size;
            if (_rig.FrameRate != null) _rig.FrameRate.Cap(fps);
        }

        private void OnDestroy()
        {
            // In the editor the pipeline's settings outlive the game.
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp) urp.renderScale = 1f;
        }
    }
}
