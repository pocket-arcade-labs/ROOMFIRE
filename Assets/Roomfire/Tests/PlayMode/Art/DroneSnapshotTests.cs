using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Roomfire.CameraRig;
using Roomfire.Core;
using Roomfire.Enemies;
using Roomfire.Tests.UiV2;
using Roomfire.Weapons;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Roomfire.Tests.Art
{
    /// <summary>
    /// The drones as the game draws them: the real Enemy, rig, materials, light and world camera, in a plain
    /// room, printed as PNGs the way UiV2SnapshotTests prints the UI (tools/ui/fetch_snapshots.py decodes
    /// them). The scene plays at 30 fixed steps a second whatever the renderer's speed: walking in, a
    /// Breacher's wind-up and blow, a shotgun tearing its head off, and the wreckage on the floor.
    /// Checked: the materials come from the project setup, the pictures are not blank, a destroyed drone is
    /// in pieces and the pieces rest on the floor. Without a graphics device it is inconclusive.
    /// </summary>
    public sealed class DroneSnapshotTests : IPrebuildSetup
    {
        private static readonly Vector2Int Size = new Vector2Int(1280, 720);
        private const float Step = 1f / 30f;

        private readonly List<Object> _made = new List<Object>();
        private RenderPipelineAsset _was, _wasQuality;
        private RenderTexture _rt;
        private Camera _camera;
        private PveContext _ctx;

        /// <summary>The project's render pipeline, enemy definitions and drone materials (reflection: the editor assembly is not referenced).</summary>
        public void Setup()
        {
#if UNITY_EDITOR
            var build = Type.GetType("Roomfire.EditorTools.ProjectSetup, Roomfire.Editor")?.GetMethod("ArtForTests");
            if (build == null) { Debug.LogError("DroneSnapshotTests: ProjectSetup.ArtForTests not found"); return; }
            build.Invoke(null, null);
#endif
        }

        [UnitySetUp]
        public IEnumerator Open()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) Assert.Inconclusive("no graphics device");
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

            var root = Keep(new GameObject("DroneSnapshot")).transform;
            var rig = ArRig.Create(root);
            _camera = rig.WorldCamera;
            foreach (var look in _camera.GetComponents<EditorLookCamera>()) look.enabled = false;
            _rt = Keep(new RenderTexture(Size.x, Size.y, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 4 });
            _camera.targetTexture = _rt;
            _camera.fieldOfView = 46f;

            var plaster = Keep(RuntimeMaterials.Lit("Plaster", new Color(0.62f, 0.60f, 0.56f), 0f, 0.1f));
            var boards = Keep(RuntimeMaterials.Lit("Boards", new Color(0.36f, 0.30f, 0.24f), 0f, 0.35f));
            Box(root, boards, new Vector3(0f, -0.05f, 0f), new Vector3(9f, 0.1f, 9f));
            Box(root, plaster, new Vector3(0f, 1.4f, 3.2f), new Vector3(9f, 2.8f, 0.1f));

            ImpactDecals.Create(root);
            _ctx = new PveContext { PlayerCamera = _camera.transform, FloorY = 0f, Fx = EnemyFx.Create(root), Debris = DebrisField.Create(root) };
            _ctx.Projectiles = ProjectilePool.Create(root, _ctx);
            _ctx.Debris.Smoked += _ctx.Fx.Smoke;
        }

        [UnityTearDown]
        public IEnumerator Close()
        {
            Time.captureDeltaTime = 0f;
            if (_camera != null) _camera.targetTexture = null;
            foreach (var o in _made) if (o != null) Object.Destroy(o);
            _made.Clear();
            yield return null;
#if UNITY_EDITOR
            GraphicsSettings.defaultRenderPipeline = _was;
            QualitySettings.renderPipeline = _wasQuality;
#endif
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator DronesWalkStrikeAndBreak()
        {
            Aim(new Vector3(0.55f, 1.15f, -1.3f), new Vector3(0f, 0.62f, 1.3f));
            var breacher = Spawn(EnemyKind.Breacher, new Vector3(-0.35f, 0.95f, 3.1f));
            var warden = Spawn(EnemyKind.Warden, new Vector3(1.1f, 1.75f, 3.1f));
            var skitter = Spawn(EnemyKind.Skitter, new Vector3(0.75f, 0.3f, 3.1f));
            Assert.AreEqual("Universal Render Pipeline/Lit", breacher.GetComponentInChildren<MeshRenderer>().sharedMaterial.shader.name);

            yield return Run(0.55f);
            Capture("drones_1_out_of_the_wall.png");
            yield return Run(0.7f);
            Capture("drones_2_walking.png");
            skitter.gameObject.SetActive(false);

            // The Breacher close up, in its wind-up and at the blow.
            Aim(new Vector3(0.9f, 1.25f, 0.1f), new Vector3(-0.2f, 0.75f, 1.6f));
            for (float t = 0f; t < 12f && Flat(breacher.transform.position - _camera.transform.position) > 1.05f; t += Step) yield return null;
            yield return Run(0.6f);
            Capture("drones_3_windup.png");
            yield return Run(0.3f);
            Capture("drones_4_blow.png");

            // Two close shotgun blasts at the head, then the rest of its health.
            var head = Part(breacher, "Head");
            for (int shot = 0; shot < 2; shot++)
            {
                for (int p = 0; p < 8; p++) Shoot(breacher, head.GetComponent<MeshRenderer>().bounds.center + UnityEngine.Random.insideUnitSphere * 0.03f, 13f);
                yield return Run(0.1f);
            }
            Assert.IsFalse(head.GetComponent<MeshRenderer>().enabled, "sixteen pellets from a metre did not take the head off");
            Capture("drones_5_head_off.png");
            int bodies = 0;
            _ctx.OnKilled = _ => bodies++;
            for (int i = 0; i < 80 && breacher.IsAlive; i++) Shoot(breacher, Part(breacher, "Body").GetComponent<MeshRenderer>().bounds.center, 13f);
            Assert.AreEqual(1, bodies, "still standing");
            yield return Run(0.14f);
            Capture("drones_6_breaking.png");
            for (int i = 0; i < 20 && warden.IsAlive; i++) Shoot(warden, warden.transform.position, 20f);
            yield return Run(2.2f);
            Capture("drones_7_wreckage.png");

            int lying = 0;
            foreach (var body in _ctx.Debris.GetComponentsInChildren<Rigidbody>())
            {
                var b = body.GetComponent<MeshRenderer>().bounds;
                Assert.Greater(b.min.y, -0.05f, body.name + " fell through the floor");
                if (b.min.y < 0.05f) lying++;
            }
            Assert.Greater(lying, 12, "the pieces are not on the floor");
        }

        private Enemy Spawn(EnemyKind kind, Vector3 portal)
        {
            EnemyDefinition def = null;
#if UNITY_EDITOR
            def = UnityEditor.AssetDatabase.LoadAssetAtPath<EnemyDefinition>("Assets/Roomfire/Data/Enemies/" + kind + ".asset");
#endif
            Assert.IsNotNull(def, "no definition for " + kind);
            var e = Enemy.Create(def, _ctx, _ctx.Fx.transform.parent);
            _ctx.Active.Add(e);
            e.Spawn(portal, Quaternion.LookRotation(Vector3.back), 1f);
            return e;
        }

        private void Shoot(Enemy e, Vector3 at, float damage)
        {
            Vector3 from = _camera.transform.position, dir = (at - from).normalized;
            if (!e.GetComponent<Collider>().Raycast(new Ray(from, dir), out RaycastHit hit, 10f)) return;
            e.OnHit(new HitInfo { WeaponId = WeaponCatalog.BastionShotgun, Point = hit.point, Normal = hit.normal, Direction = dir, Distance = hit.distance, Damage = damage, Pellets = 1 });
        }

        private static Transform Part(Enemy e, string name) => e.transform.GetChild(0).Find(name);
        private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        private void Aim(Vector3 from, Vector3 at) => _camera.transform.SetPositionAndRotation(from, Quaternion.LookRotation(at - from));

        private static IEnumerator Run(float seconds)
        {
            for (float t = 0f; t < seconds; t += Step) yield return null;
        }

        private void Capture(string file)
        {
            _camera.Render();
            var tex = new Texture2D(Size.x, Size.y, TextureFormat.RGB24, false);
            var prev = RenderTexture.active;
            RenderTexture.active = _rt;
            tex.ReadPixels(new Rect(0, 0, Size.x, Size.y), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            var px = tex.GetPixels32();
            bool blank = true;
            for (int i = 0; i < px.Length && blank; i += 131) blank = Mathf.Abs(px[i].r - px[0].r) < 3 && Mathf.Abs(px[i].g - px[0].g) < 3;
            UiV2SnapshotTests.Print(file, tex.EncodeToPNG());
            Object.Destroy(tex);
            Assert.IsFalse(blank, file + " is one flat colour");
        }

        private static void Box(Transform parent, Material material, Vector3 at, Vector3 size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.layer = Layers.Room;
            go.transform.SetParent(parent, false);
            go.transform.position = at;
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        private T Keep<T>(T o) where T : Object
        {
            _made.Add(o);
            return o;
        }
    }
}
