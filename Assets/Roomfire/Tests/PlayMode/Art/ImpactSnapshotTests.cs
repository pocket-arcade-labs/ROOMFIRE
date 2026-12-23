using System.Collections;
using NUnit.Framework;
using Roomfire.Core;
using Roomfire.Effects;
using Roomfire.Enemies;
using Roomfire.Multiplayer;
using Roomfire.Weapons;
using UnityEngine;
using UnityEngine.TestTools;

namespace Roomfire.Tests.Art
{
    /// <summary>
    /// What shots do (DECISIONS 132) as the game draws it: holes, chips and dust on a wall and a floor, armour
    /// breaking off a player, a drone's shots in the air. Checked: every hit on the room leaves its mark, no
    /// hit on a person ever does, and a fallen player's plate ends up on the floor.
    /// </summary>
    public sealed class ImpactSnapshotTests : ArtScene
    {
        /// <summary>A person fills the middle of the picture.</summary>
        private sealed class SomebodyThere : IBodyCheck
        {
            public bool Available => true;
            public bool BodyAt(Vector2 v) => Mathf.Abs(v.x - 0.5f) < 0.1f && v.y < 0.85f;
        }

        private ImpactFx _fx;
        private ImpactDecals _marks;
        private Transform _root;
        private IBodyCheck _was;

        protected override void Dress(Transform root)
        {
            _root = root;
            _was = BodyCheck.Current;
            _marks = ImpactDecals.Create(root);
            _fx = ImpactFx.Create(root);
        }

        [TearDown]
        public void NobodyThere()
        {
            BodyCheckSetup.SetActive(false);
            if (_was != null) BodyCheck.Current = _was;
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator ShotsMarkTheRoom()
        {
            Aim(new Vector3(0f, 1.45f, 1.35f), new Vector3(0f, 1.4f, WallZ));
            yield return Run(0.1f);
            See();
            for (int i = 0; i < 3; i++)
            {
                Fire(WeaponCatalog.CorvinRifle, new Vector3(-0.24f + 0.2f * i, 1.44f - 0.09f * (i % 2), WallZ), 1, 0f);
                yield return Run(0.09f);
            }
            Capture("impact_1_rifle.png");
            Assert.AreEqual(3, _marks.Count, "a hit on the wall left no mark");
            Assert.Greater(_fx.Chips, 8, "nothing flew off the wall");
            yield return Run(1.6f);
            Capture("impact_2_rifle_after.png");

            Fire(WeaponCatalog.BastionShotgun, new Vector3(0.36f, 1.4f, WallZ), 8, 0.075f);
            yield return Run(0.1f);
            Capture("impact_3_shotgun.png");
            Assert.AreEqual(11, _marks.Count, "a pellet left no mark");
            yield return Run(2.4f);
            Capture("impact_4_shotgun_after.png");
            Aim(new Vector3(0.12f, 1.46f, WallZ - 0.5f), new Vector3(0.27f, 1.41f, WallZ));
            Capture("impact_4_shotgun_close.png");
            Aim(new Vector3(1.05f, 1.5f, 2.62f), new Vector3(0.2f, 1.38f, WallZ));
            Capture("impact_5_from_the_side.png");

            Aim(new Vector3(0f, 1.3f, 0.7f), new Vector3(0.05f, 0f, 1.9f));
            See();
            for (int i = 0; i < 4; i++) Fire(WeaponCatalog.CorvinRifle, new Vector3(-0.2f + 0.14f * i, 0f, 1.8f + 0.11f * (i % 2)), 1, 0f);
            yield return Run(0.12f);
            Capture("impact_6_floor.png");
            yield return Run(1.6f);
            Capture("impact_6_floor_after.png");
            Assert.AreEqual(15, _marks.Count);
            _fx.Clear();
            Assert.AreEqual(0, _marks.Count);
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator APlayerLosesArmourAndNothingElse()
        {
            BodyCheck.Current = new SomebodyThere();
            BodyCheckSetup.SetActive(true);
            var body = Figure(new Vector3(0f, 0f, 2.2f));
            Aim(new Vector3(0f, 1.5f, 0f), new Vector3(0f, 1.12f, 2.2f));
            yield return Run(0.1f);
            See();
            Fire(WeaponCatalog.CorvinRifle, new Vector3(0.06f, 1.3f, 2.05f), 1, 0f);
            Assert.Greater(_fx.Shards, 5, "no armour came off");
            yield return Run(0.07f);
            Capture("impact_7_armour.png");
            Assert.AreEqual(0, _marks.Count, "a mark on a player");

            // Somebody who is no player walks through a film: the shot lands on the wall behind them, and leaves nothing.
            body.enabled = false;
            _fx.Setting = FxSetting.Filming;
            Fire(WeaponCatalog.CorvinRifle, new Vector3(0f, 1.2f, WallZ), 1, 0f);
            _fx.Setting = FxSetting.Match;
            Fire(WeaponCatalog.CorvinRifle, new Vector3(0f, 1.2f, WallZ), 1, 0f);
            Assert.AreEqual(0, _marks.Count, "a mark on a person");

            yield return Run(1.5f);
            _fx.Down(new Vector3(0f, 1.28f, 2.2f), Vector3.back, Vector3.forward, 0f);
            yield return Run(0.1f);
            Capture("impact_8_down.png");
            yield return Run(0.22f);
            Capture("impact_9_falling.png");
            yield return Run(2.4f);
            Aim(new Vector3(0f, 1.45f, 0.1f), new Vector3(0f, 0.2f, 1.75f));
            Capture("impact_10_plate.png");
            int lying = 0;
            foreach (var piece in _fx.Debris.GetComponentsInChildren<Rigidbody>())
            {
                var b = piece.GetComponent<MeshRenderer>().bounds;
                Assert.Greater(b.min.y, -0.05f, "a piece fell through the floor");
                if (b.min.y < 0.05f) lying++;
            }
            Assert.AreEqual(6, lying, "pieces of the plate on the floor");
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator ShotsOfADroneStandOut()
        {
            Aim(new Vector3(0f, 1.5f, 0f), new Vector3(0f, 1.4f, WallZ));
            var ctx = new PveContext { PlayerCamera = Eye.transform, FloorY = 0f, Fx = _fx, Debris = _fx.Debris };
            var pool = ProjectilePool.Create(_root, ctx);
            pool.Fire(new Vector3(-1.1f, 1.7f, 2.9f), new Vector3(1.6f, 0f, -0.4f), 5f);
            pool.Fire(new Vector3(0.9f, 1.8f, 2.9f), new Vector3(-0.3f, 0f, -3.2f), 5f);
            pool.Fire(new Vector3(0.6f, 1.1f, 2.6f), new Vector3(-0.4f, -3f, -1.2f), 5f);
            yield return Run(0.3f);
            Capture("impact_11_drone_shots.png");
        }

        /// <summary>The wall's colour, as the camera image tells it on a phone.</summary>
        private void See()
        {
            Color c = Centre();
            _fx.Colour.Set(c, Mathf.Clamp(RoomColour.Luminance(new Vector3(c.r, c.g, c.b)) * 1.25f, 0.25f, 0.85f));
        }

        private void Fire(int weapon, Vector3 at, int pellets, float spread)
        {
            Vector3 from = Eye.transform.position;
            for (int p = 0; p < pellets; p++)
            {
                Vector3 dir = (at + Random.insideUnitSphere * spread - from).normalized;
                if (Physics.Raycast(from, dir, out RaycastHit hit, 20f, Layers.HitscanMask)) _fx.OnImpact(hit, dir);
                else _fx.OnMissed(dir);
            }
            _fx.OnFired(new ShotEvent { WeaponId = weapon, Origin = from, Direction = (at - from).normalized });
        }

        /// <summary>A plain figure of a person's size, and the capsule the match hits.</summary>
        private Collider Figure(Vector3 feet)
        {
            var shirt = Keep(RuntimeMaterials.Lit("Shirt", new Color(0.23f, 0.30f, 0.38f), 0f, 0.15f));
            var jeans = Keep(RuntimeMaterials.Lit("Jeans", new Color(0.12f, 0.15f, 0.22f), 0f, 0.15f));
            var skin = Keep(RuntimeMaterials.Lit("Skin", new Color(0.62f, 0.45f, 0.36f), 0f, 0.3f));
            Limb(PrimitiveType.Capsule, shirt, feet + new Vector3(0f, 1.18f, 0f), new Vector3(0.40f, 0.34f, 0.24f), 0f);
            Limb(PrimitiveType.Sphere, skin, feet + new Vector3(0f, 1.66f, 0f), new Vector3(0.17f, 0.24f, 0.21f), 0f);
            foreach (int side in new[] { -1, 1 })
            {
                Limb(PrimitiveType.Capsule, shirt, feet + new Vector3(side * 0.25f, 1.16f, 0f), new Vector3(0.11f, 0.30f, 0.12f), side * 9f);
                Limb(PrimitiveType.Capsule, jeans, feet + new Vector3(side * 0.10f, 0.45f, 0f), new Vector3(0.16f, 0.46f, 0.17f), side * 2f);
            }
            var go = new GameObject("Hitbox") { layer = Layers.PlayerHitbox };
            go.transform.SetParent(_root, false);
            go.transform.position = feet;
            var c = go.AddComponent<CapsuleCollider>();
            c.center = new Vector3(0f, 0.9f, 0f);
            c.height = 1.8f;
            c.radius = 0.22f;
            return c;
        }

        private void Limb(PrimitiveType shape, Material material, Vector3 at, Vector3 size, float lean)
        {
            var go = GameObject.CreatePrimitive(shape);
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(_root, false);
            go.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, 0f, lean));
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = material;
        }
    }
}
