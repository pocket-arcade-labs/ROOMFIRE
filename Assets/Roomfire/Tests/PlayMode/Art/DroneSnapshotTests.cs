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
    /// pictures are not blank, a destroyed drone is in pieces and the pieces rest on the floor.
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
            skitter.gameObject.SetActive(false);

            // The Breacher close up, in its wind-up and at the blow.
            Aim(new Vector3(0.9f, 1.25f, 0.1f), new Vector3(-0.2f, 0.75f, 1.6f));
            for (float t = 0f; t < 12f && Flat(breacher.transform.position - Eye.transform.position) > 1.05f; t += Step) yield return null;
            yield return Run(0.6f);
            Capture("drones_3_windup.png");
            yield return Run(0.3f);
            Capture("drones_4_blow.png");

            // Two close shotgun blasts at the head, then the rest of its health.
            var head = Part(breacher, "Head");
            for (int shot = 0; shot < 2; shot++)
            {
                for (int p = 0; p < 8; p++) Shoot(breacher, head.GetComponent<MeshRenderer>().bounds.center + Random.insideUnitSphere * 0.03f, 13f);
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
            if (!e.GetComponent<Collider>().Raycast(new Ray(from, dir), out RaycastHit hit, 10f)) return;
            e.OnHit(new HitInfo { WeaponId = WeaponCatalog.BastionShotgun, Point = hit.point, Normal = hit.normal, Direction = dir, Distance = hit.distance, Damage = damage, Pellets = 1 });
        }

        private static Transform Part(Enemy e, string name) => e.transform.GetChild(0).Find(name);
        private static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;
    }
}
