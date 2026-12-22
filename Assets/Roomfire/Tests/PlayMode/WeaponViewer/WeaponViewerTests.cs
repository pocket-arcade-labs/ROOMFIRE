using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Roomfire.CameraRig;
using Roomfire.Core;
using Roomfire.UI;
using Roomfire.Weapons;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Roomfire.Tests
{
    /// <summary>
    /// Opens the real weapon viewer on the real weapon assets, shows, fires and reloads all six weapons, and
    /// prints what the screen shows as PNGs to the log (RFSNAP1 markers; tools/ui/fetch_snapshots.py reads
    /// them). The 3D view and the UI panel are rendered to their own textures and put together here as the
    /// phone's framebuffer does (linear blending, premultiplied UI).
    /// </summary>
    public sealed class WeaponViewerTests : IPrebuildSetup
    {
        private const string Marker = "RFSNAP1";
        private const int Width = 2340, Height = 1080, ChunkChars = 8000;

        private RenderTexture _scene, _ui;
        private readonly List<string> _errors = new List<string>();

        public void Setup()
        {
#if UNITY_EDITOR
            // By name: the editor assembly is not referenced from a PlayMode test.
            var t = Type.GetType("Roomfire.EditorTools.ProjectSetup, Roomfire.Editor");
            var run = t?.GetMethod("RunWeaponAssets");
            if (run == null) throw new InvalidOperationException("ProjectSetup.RunWeaponAssets not found");
            run.Invoke(null, null);
#endif
        }

        private void OnLog(string text, string stack, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            if (_errors.Count < 20) _errors.Add(type + ": " + text + "\n" + stack);
        }

        [UnityTest, Timeout(1500000)]
        public IEnumerator EveryWeaponShowsFiresAndReloads()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Inconclusive("no graphics device (-nographics): nothing to render");
            // Errors are collected and judged at the end, so one does not cost the pictures.
            LogAssert.ignoreFailingMessages = true;
            Application.logMessageReceived += OnLog;
            var trace = Application.GetStackTraceLogType(LogType.Log);
            Application.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);

            var config = GameConfig.Instance;
            var panel = config.PanelSettings;
            var problems = new List<string>();
            _scene = Target("Scene");
            _ui = Target("Ui");
            var shown = Object.Instantiate(panel);
            shown.targetTexture = _ui;
            shown.clearColor = true;
            shown.colorClearValue = Color.clear;
            var root = new GameObject("ViewerTest");
            int pictures = 0;
            try
            {
                Time.captureDeltaTime = 1f / 60f;
                config.PanelSettings = shown;
                ArRig.Create(root.transform);

                // The lobby, with the button that opens the viewer.
                var hudGo = new GameObject("MpHud");
                hudGo.transform.SetParent(root.transform, false);
                var hud = hudGo.AddComponent<MpHud>();
                hud.Init(config);
                hud.SetMode("TEAM DEATHMATCH");
                hud.SetWeapon("CORVIN LQ-37", "ASSAULT RIFLE");
                hud.SetRoster(new[] { new MpRosterEntry { Name = "PLAYER", IsLocal = true, Team = Team.Alpha } });
                hud.ShowLobby(Texture2D.whiteTexture, "ABC123");
                yield return Frames(8);
                foreach (var sheet in Resources.LoadAll<StyleSheet>("UI/MpHud")) Debug.Log("viewer test: UI/MpHud style sheet '" + sheet.name + "'");
                Debug.Log("viewer test: a single load returns '" + Resources.Load<StyleSheet>("UI/MpHud").name + "'");
                var lobby = hud.GetComponent<UIDocument>().rootVisualElement;
                foreach (var n in new[] { "mp-qr", "mp-lobby-weapon-view", "mp-start", "mp-close" })
                {
                    var box = lobby.Q(n).worldBound;
                    if (box.height < 100f || box.yMin < 0f || box.yMax > lobby.worldBound.height)
                        problems.Add("lobby: " + n + " is off the screen or flat: " + box);
                }
                Print("viewer_lobby.png", Picture(null));
                pictures++;
                hud.Show(MpHud.Screen.None);

                var viewGo = new GameObject("WeaponViewer");
                viewGo.transform.SetParent(root.transform, false);
                var viewer = viewGo.AddComponent<WeaponViewer>();
                viewer.Init(config);
                viewer.Camera.targetTexture = _scene;
                viewer.Open(WeaponCatalog.WaspSidearm);

                for (int id = WeaponCatalog.WaspSidearm; id <= WeaponCatalog.MorrowLmg; id++)
                {
                    string name = id + "_" + WeaponCatalog.DisplayNames[id].Replace(' ', '_');
                    viewer.Show(id);
                    float until = Time.realtimeSinceStartup + 60f;
                    while (viewer.Loading && Time.realtimeSinceStartup < until) yield return null;
                    var def = viewer.Rig.Controller.Definition;
                    if (viewer.Loading || def.Id != id) { problems.Add(name + ": did not load"); continue; }
                    if (!ViewModelArt.HasArt(def)) problems.Add(name + ": shows the placeholder, not its model");
                    if (!def.Stats.Equals(WeaponCatalog.Get(id))) problems.Add(name + ": stats differ from the catalog");

                    viewer.SetInHand(false);
                    viewer.SetView(WeaponViewer.DefaultYaw, WeaponViewer.DefaultPitch, 1f);
                    yield return Frames(12);
                    Print("viewer_" + name + ".png", Picture(viewer.Camera));
                    viewer.SetInHand(true);
                    yield return Frames(4);
                    Print("viewer_" + name + "_hand.png", Picture(viewer.Camera));
                    viewer.SetInHand(false);
                    pictures += 2;

                    // One shot: the flash is on in the shot's frame and the next, and the weapon turns.
                    var weapon = viewer.Rig.Controller;
                    int full = weapon.AmmoInMag;
                    var rest = viewer.Rig.transform.localRotation;
                    viewer.SetFire(true);
                    yield return null;
                    viewer.SetFire(false);
                    yield return null;
                    bool corvin = id == WeaponCatalog.CorvinRifle;
                    if (corvin) { yield return Frames(1); }
                    if (corvin) { Print("viewer_" + name + "_fire.png", Picture(viewer.Camera)); pictures++; }
                    float turn = 0f;
                    for (int i = 0; i < 15; i++)
                    {
                        turn = Mathf.Max(turn, Quaternion.Angle(rest, viewer.Rig.transform.localRotation));
                        yield return null;
                    }
                    if (weapon.AmmoInMag != full - 1) problems.Add(name + ": one press fired " + (full - weapon.AmmoInMag) + " shots");
                    if (turn < 0.5f) problems.Add(name + ": no recoil (" + turn + " degrees)");

                    viewer.Reload();
                    if (!weapon.IsReloading) problems.Add(name + ": reload did not start");
                    Time.captureDeltaTime = 1f / 20f;
                    bool taken = false;
                    turn = 0f;
                    for (int i = 0; i < 400 && weapon.IsReloading; i++)
                    {
                        turn = Mathf.Max(turn, Quaternion.Angle(rest, viewer.Rig.transform.localRotation));
                        if (corvin && !taken && weapon.ReloadProgress > 0.3f)
                        {
                            taken = true;
                            Print("viewer_" + name + "_reload.png", Picture(viewer.Camera));
                            pictures++;
                        }
                        yield return null;
                    }
                    Time.captureDeltaTime = 1f / 60f;
                    if (weapon.IsReloading || weapon.AmmoInMag != full) problems.Add(name + ": reload did not finish full");
                    if (turn < 3f) problems.Add(name + ": the reload does not move the weapon (" + turn + " degrees)");

                    // A full magazine reloads on request too.
                    viewer.Reload();
                    if (!weapon.IsReloading) problems.Add(name + ": no reload with a full magazine");
                }

                viewer.Close();
                yield return Frames(3);
                if (viewer.IsOpen || viewer.Rig != null || viewer.Camera.isActiveAndEnabled) problems.Add("the viewer did not close");
                Debug.Log(Marker + " DONE " + pictures + " viewer");
            }
            finally
            {
                Time.captureDeltaTime = 0f;
                config.PanelSettings = panel;
                Object.Destroy(root);
                Application.SetStackTraceLogType(LogType.Log, trace);
                Application.logMessageReceived -= OnLog;
                LogAssert.ignoreFailingMessages = false;
            }
            yield return null;
            shown.targetTexture = null;
            Object.Destroy(shown);
            _scene.Release();
            _ui.Release();
            problems.AddRange(_errors);
            Assert.IsEmpty(problems, string.Join("\n", problems));
        }

        private static IEnumerator Frames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        private static RenderTexture Target(string name)
        {
            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = name };
            rt.Create();
            return rt;
        }

        /// <summary>The screen: <paramref name="camera"/>'s view (none: the menu's dark room) under the UI.</summary>
        private byte[] Picture(Camera camera)
        {
            if (camera != null) camera.Render();
            var ui = Read(_ui);
            var scene = camera != null ? Read(_scene) : null;
            var room = new Color32(31, 31, 33, 255);
            var linear = new float[256];
            for (int i = 0; i < 256; i++) linear[i] = Mathf.GammaToLinearSpace(i / 255f);
            byte Blend(byte over, byte under, byte a) =>
                (byte)Mathf.RoundToInt(255f * Mathf.LinearToGammaSpace(Mathf.Clamp01(linear[over] + linear[under] * (1f - a / 255f))));
            for (int i = 0; i < ui.Length; i++)
            {
                var o = ui[i];
                var u = scene != null ? scene[i] : room;
                ui[i] = o.a == 0 ? new Color32(u.r, u.g, u.b, 255)
                                 : new Color32(Blend(o.r, u.r, o.a), Blend(o.g, u.g, o.a), Blend(o.b, u.b, o.a), 255);
            }
            var tex = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
            tex.SetPixels32(ui);
            var png = tex.EncodeToPNG();
            Object.Destroy(tex);
            return png;
        }

        private static Color32[] Read(RenderTexture rt)
        {
            var before = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            RenderTexture.active = before;
            var px = tex.GetPixels32();
            Object.Destroy(tex);
            return px;
        }

        private static void Print(string file, byte[] data)
        {
            string b64 = Convert.ToBase64String(data);
            Debug.Log(Marker + " BEGIN " + file + " " + b64.Length + " " + data.Length);
            int n = 0;
            for (int at = 0; at < b64.Length; at += ChunkChars)
                Debug.Log(Marker + " " + (++n).ToString("D4") + " " + b64.Substring(at, Math.Min(ChunkChars, b64.Length - at)));
            Debug.Log(Marker + " END " + file);
        }
    }
}
