using System.Collections;
using NUnit.Framework;
using Roomfire.Core;
using Roomfire.Effects;
using Roomfire.Enemies;
using Roomfire.Weapons;
using UnityEngine;
using UnityEngine.TestTools;

namespace Roomfire.Tests.Art
{
    /// <summary>
    /// The drones as the game draws them: walking in, a Breacher's wind-up and blow, a shotgun tearing its
    /// head off, and the wreckage on the floor. Checked: the materials come from the project setup, the
    /// pictures are not blank, a shot hits what shows of a Breacher also while it strikes, a destroyed drone
    /// is in pieces and the pieces rest on the floor.
    /// </summary>
    public sealed class DroneSnapshotTests : ArtScene
    {
        private PveContext _ctx;

        protected override void Dress(Transform root)
        {
            ImpactDecals.Create(root);
            var fx = ImpactFx.Create(root);
            _ctx = new PveContext { PlayerCamera = Eye.transform, FloorY = 0f, Fx = fx, Debris = fx.Debris };
            _ctx.Projectiles = ProjectilePool.Create(root, _ctx);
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
            // Out of the picture, and out of the Breacher's way: drones keep apart from all that are in play.
            _ctx.Active.Remove(skitter);
            skitter.gameObject.SetActive(false);

            // The Breacher close up: the ram drawn back, and the frame in which it lands.
            Aim(new Vector3(0.9f, 1.25f, 0.1f), new Vector3(-0.2f, 0.75f, 1.6f));
            var ram = Part(breacher, "RamHead");
            float rest = Part(breacher.Definition.Prefab.transform, "RamHead").localPosition.z, back = rest - 0.12f, home = rest + 0.21f;
            for (float t = 0f; t < 20f && ram.localPosition.z > back; t += Step) yield return null;
            Assert.LessOrEqual(ram.localPosition.z, back, "it does not draw the ram back");
            Capture("drones_3_windup.png");
            HitWhereItShows(breacher, "drawn back");
            for (float t = 0f; t < 2f && ram.localPosition.z < home; t += Step) yield return null;
            Assert.GreaterOrEqual(ram.localPosition.z, home, "it does not strike");
            Capture("drones_4_blow.png");
            HitWhereItShows(breacher, "in its blow");
            yield return GunAt(ram, breacher);

            // Two close shotgun blasts at the head, then the rest of its health.
            var head = Part(breacher, "Head");
            for (int shot = 0; shot < 2; shot++)
            {
                for (int p = 0; p < 8; p++) Shoot(breacher, Middle(head) + Random.insideUnitSphere * 0.03f, 13f);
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
            Vector3 from = Eye.transform.position, dir = (at - from).normalized;
            Physics.SyncTransforms();
            if (!Meets(e, new Ray(from, dir), out RaycastHit hit)) return;
            e.OnHit(new HitInfo { WeaponId = WeaponCatalog.BastionShotgun, Point = hit.point, Normal = hit.normal, Direction = dir, Distance = hit.distance, Damage = damage, Pellets = 1 });
        }

        private static bool Meets(Enemy e, Ray ray, out RaycastHit hit) =>
            Physics.Raycast(ray, out hit, 10f, 1 << Layers.Enemy, QueryTriggerInteraction.Ignore) && hit.collider.transform.IsChildOf(e.transform);

        /// <summary>Shots from the eye all over the drone: every one that would strike what is drawn of it must count.</summary>
        private void HitWhereItShows(Enemy e, string when)
        {
            Physics.SyncTransforms();
            var parts = e.transform.GetChild(0).GetComponentsInChildren<MeshFilter>();
            Vector3 from = Eye.transform.position, middle = e.transform.position;
            Vector3 right = Vector3.Cross(Vector3.up, middle - from).normalized;
            int shown = 0, hit = 0;
            for (float up = -0.9f; up < 1.2f; up += 0.04f)
                for (float side = -1.2f; side < 1.2f; side += 0.04f)
                {
                    var ray = new Ray(from, middle + right * side + Vector3.up * up - from);
                    bool shows = false;
                    foreach (var p in parts)
                    {
                        Vector3 o = p.transform.InverseTransformPoint(ray.origin), d = p.transform.InverseTransformDirection(ray.direction);
                        if (MeshTrace.For(p.sharedMesh).Raycast(o, d, 10f, out _, out _)) { shows = true; break; }
                    }
                    if (!shows) continue;
                    shown++;
                    if (Meets(e, ray, out _)) hit++;
                }
            Debug.Log($"[drones] {e.Definition.DisplayName} {when}: {hit} of {shown} shots at what shows of it hit");
            Assert.Greater(shown, 300, "the drone is not in view");
            Assert.GreaterOrEqual(hit, shown * 0.98f, when + ", shots pass through what the player sees");
        }

        /// <summary>One round of the game's own gun at the ram, which reaches out of the drone's body.</summary>
        private IEnumerator GunAt(Transform ram, Enemy e)
        {
            Quaternion look = Eye.transform.rotation;
            Eye.transform.LookAt(ram.GetComponent<MeshRenderer>().bounds.center);
            var gun = Eye.gameObject.AddComponent<WeaponController>();
            var input = new PlayerInputState { FireHeld = true };
            Collider struck = null;
            gun.Fired += shot => struck = shot.HitCollider;
            gun.Init(Eye, input, Keep(WeaponDefinition.CreateRuntimeDefault(WeaponCatalog.CorvinRifle)));
            float before = e.Health;
            for (int i = 0; i < 5 && struck == null; i++) yield return null;
            Object.Destroy(gun);
            Eye.transform.rotation = look;
            Assert.IsNotNull(struck, "the gun did not fire or hit nothing");
            Assert.AreEqual(ram.name, struck.name, "the ram did not take the shot");
            Assert.Less(e.Health, before, "a hit on the ram does the drone no harm");
        }

        private static Transform Part(Enemy e, string name) => Part(e.transform.GetChild(0), name);

        private static Transform Part(Transform model, string name) => model.Find(name);

        /// <summary>The middle of what shows of a part; its box would count a thin aerial like the rest.</summary>
        private static Vector3 Middle(Transform part)
        {
            var points = part.GetComponent<MeshFilter>().sharedMesh.vertices;
            var sum = Vector3.zero;
            foreach (var p in points) sum += p;
            return part.TransformPoint(sum / points.Length);
        }
    }
}
