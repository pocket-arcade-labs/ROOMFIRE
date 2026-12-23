using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Roomfire.CameraRig;
using Roomfire.Tests.UiV2;
using Roomfire.Weapons;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Roomfire.Tests.Art
{
    /// <summary>
    /// A plain room seen by the game's own world camera, light and materials, for tests that print pictures of
    /// what the game draws, the way UiV2SnapshotTests prints the UI (tools/ui/fetch_snapshots.py decodes them).
    /// It plays at 30 fixed steps a second whatever the renderer's speed; only the pictures are drawn large.
    /// Drawn in floats and encoded here: into an sRGB texture, the OpenGL editor these tests run in blends
    /// see-through things without the encoding, and dust and plaster come out nearly black. Phones (Metal,
    /// Vulkan) blend in linear light, as these pictures do.
    /// Without a graphics device the tests are inconclusive.
    /// </summary>
    public abstract class ArtScene : IPrebuildSetup
    {
        protected const float Step = 1f / 30f;
        /// <summary>The front of the wall behind everything (m), and the floor at 0.</summary>
        protected const float WallZ = 3.15f;
        /// <summary>The pictures' size.</summary>
        protected virtual Vector2Int Size => new Vector2Int(1280, 720);
        /// <summary>The method of ProjectSetup that prepares what this fixture draws.</summary>
        protected virtual string Builder => "ArtForTests";

        private readonly List<Object> _made = new List<Object>();
        private RenderPipelineAsset _was, _wasQuality;
        private RenderTexture _large, _small;

        protected Camera Eye { get; private set; }

        /// <summary>The project's render pipeline, definitions and materials (reflection: the editor assembly is not referenced).</summary>
        public void Setup()
        {
#if UNITY_EDITOR
            var build = Type.GetType("Roomfire.EditorTools.ProjectSetup, Roomfire.Editor")?.GetMethod(Builder);
            if (build == null) { Debug.LogError("ArtScene: ProjectSetup." + Builder + " not found"); return; }
            build.Invoke(null, null);
#endif
        }

        [UnitySetUp]
        public IEnumerator Open()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Inconclusive("no graphics device");
            Assert.AreEqual(ColorSpace.Linear, QualitySettings.activeColorSpace, "the phones draw in linear light");
#if UNITY_EDITOR
            UnityEditor.ShaderUtil.allowAsyncCompilation = false; // or the first pictures are cyan
            _was = GraphicsSettings.defaultRenderPipeline;
            _wasQuality = QualitySettings.renderPipeline;
            var pipeline = UnityEditor.AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>("Assets/Roomfire/Settings/RoomfireURP.asset");
            Assert.IsNotNull(pipeline, "the project setup made no render pipeline");
            GraphicsSettings.defaultRenderPipeline = pipeline;
            QualitySettings.renderPipeline = pipeline;
#endif
            Time.captureDeltaTime = Step;
            yield return null;

            var root = Keep(new GameObject(GetType().Name)).transform;
            var rig = ArRig.Create(root);
            Eye = rig.WorldCamera;
            // On a phone both cameras have the screen's shape. Here the pictures are wider than the test's window, and
            // the held weapon's camera would leave out the parts outside the window.
            rig.ViewModelCamera.aspect = (float)Size.x / Size.y;
            foreach (var look in Eye.GetComponents<EditorLookCamera>()) look.enabled = false;
            _large = Keep(new RenderTexture(Size.x, Size.y, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { antiAliasing = 4 });
            _small = Keep(new RenderTexture(Size.x / 20, Size.y / 20, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear));
            Eye.targetTexture = _small;
            Eye.fieldOfView = 46f;

            var plaster = Keep(RuntimeMaterials.Lit("Plaster", new Color(0.62f, 0.60f, 0.56f), 0f, 0.1f));
            var boards = Keep(RuntimeMaterials.Lit("Boards", new Color(0.36f, 0.30f, 0.24f), 0f, 0.35f));
            Box(root, boards, new Vector3(0f, -0.05f, 0f), new Vector3(9f, 0.1f, 9f));
            Box(root, plaster, new Vector3(0f, 1.4f, WallZ + 0.05f), new Vector3(9f, 2.8f, 0.1f));
            Dress(root);
        }

        /// <summary>What this fixture's tests need in the room.</summary>
        protected abstract void Dress(Transform root);

        [UnityTearDown]
        public IEnumerator Close()
        {
            Time.captureDeltaTime = 0f;
            if (Eye != null) Eye.targetTexture = null;
            foreach (var o in _made) if (o != null) Object.Destroy(o);
            _made.Clear();
            yield return null;
#if UNITY_EDITOR
            GraphicsSettings.defaultRenderPipeline = _was;
            QualitySettings.renderPipeline = _wasQuality;
#endif
        }

        protected void Aim(Vector3 from, Vector3 at) => Eye.transform.SetPositionAndRotation(from, Quaternion.LookRotation(at - from));

        protected static IEnumerator Run(float seconds)
        {
            for (float t = 0f; t < seconds; t += Step) yield return null;
        }

        /// <summary>Prints what the camera sees.</summary>
        protected void Capture(string file)
        {
            var tex = Shoot();
            var px = tex.GetPixels32();
            bool blank = true;
            for (int i = 0; i < px.Length && blank; i += 131) blank = Mathf.Abs(px[i].r - px[0].r) < 3 && Mathf.Abs(px[i].g - px[0].g) < 3;
            UiV2SnapshotTests.Print(file, tex.EncodeToPNG());
            Object.Destroy(tex);
            Assert.IsFalse(blank, file + " is one flat colour");
        }

        /// <summary>The colour in the middle of the picture, linear: what the camera image tells the game on a phone.</summary>
        protected Color Centre()
        {
            var tex = Shoot();
            Color32 c = tex.GetPixels32()[Size.y / 2 * Size.x + Size.x / 2]; // the bytes, as the camera image has them
            Object.Destroy(tex);
            return new Color(Mathf.GammaToLinearSpace(c.r / 255f), Mathf.GammaToLinearSpace(c.g / 255f), Mathf.GammaToLinearSpace(c.b / 255f));
        }

        /// <summary>What the camera sees as brightness values, the top row first, as a phone's camera hands its picture over.</summary>
        protected byte[] Luma(out int w, out int h)
        {
            var tex = Shoot();
            var px = tex.GetPixels32();
            Object.Destroy(tex);
            w = Size.x;
            h = Size.y;
            var luma = new byte[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var c = px[(h - 1 - y) * w + x];
                    luma[y * w + x] = (byte)((c.r * 77 + c.g * 150 + c.b * 29) >> 8);
                }
            return luma;
        }

        private Texture2D Shoot()
        {
            Eye.targetTexture = _large;
            Eye.Render();
            var light = new Texture2D(Size.x, Size.y, TextureFormat.RGBAHalf, false, true);
            var prev = RenderTexture.active;
            RenderTexture.active = _large;
            light.ReadPixels(new Rect(0, 0, Size.x, Size.y), 0, 0);
            RenderTexture.active = prev;
            Eye.targetTexture = _small;
            var px = light.GetPixels();
            Object.Destroy(light);
            var bytes = new Color32[px.Length];
            for (int i = 0; i < px.Length; i++) bytes[i] = new Color32(Byte(px[i].r), Byte(px[i].g), Byte(px[i].b), 255);
            var tex = new Texture2D(Size.x, Size.y, TextureFormat.RGB24, false);
            tex.SetPixels32(bytes);
            tex.Apply();
            return tex;
        }

        private static byte Byte(float linear) => (byte)Mathf.RoundToInt(Mathf.LinearToGammaSpace(Mathf.Clamp01(linear)) * 255f);

        private static void Box(Transform parent, Material material, Vector3 at, Vector3 size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.layer = Layers.Room;
            go.transform.SetParent(parent, false);
            go.transform.position = at;
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        protected T Keep<T>(T o) where T : Object
        {
            _made.Add(o);
            return o;
        }
    }
}
