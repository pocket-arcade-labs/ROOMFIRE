using System.Collections;
using NUnit.Framework;
using Roomfire.Core;
using Roomfire.Effects;
using Roomfire.Enemies;
using Roomfire.Weapons;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

namespace Roomfire.Tests.Art
{
    /// <summary>
    /// Drones break through the player's wall and floor (WallBreach, DECISIONS 140) as the game draws it: the
    /// cracks, the burst, a drone on its way out of the dark, the hole from the side, and what is left. The room
    /// is drawn as the camera's picture is, under everything and without depth.
    /// Checked: a mark goes with the piece of wall it was on and one beside it stays, the wall is gone exactly
    /// where the hole is, a shot reaches a drone still inside, the pieces lie on the floor, and the wall is
    /// whole again in the end.
    /// </summary>
    public sealed class BreachSnapshotTests : ArtScene
    {
        private static readonly Quaternion IntoRoom = Quaternion.LookRotation(Vector3.back, Vector3.up);

        private Transform _root;
        private ImpactFx _fx;
        private ImpactDecals _marks;
        private PveContext _ctx;

        protected override void Dress(Transform root)
        {
            _root = root;
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>())
            {
                if (r.gameObject.layer != Layers.Room) continue;
                bool wall = r.transform.position.y > 1f;
                r.sharedMaterial.SetFloat("_ZWrite", 0f);
                r.sharedMaterial.renderQueue = (int)RenderQueue.Background + (wall ? 1 : 0);
            }
            _marks = ImpactDecals.Create(root);
            _fx = ImpactFx.Create(root);
            _ctx = new PveContext { PlayerCamera = Eye.transform, FloorY = 0f, Fx = _fx, Debris = _fx.Debris };
            _ctx.Projectiles = ProjectilePool.Create(root, _ctx);
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator DronesBreakThroughTheWall()
        {
            Aim(new Vector3(0.1f, 1.4f, -0.5f), new Vector3(0f, 1.05f, WallZ));
            yield return Run(0.1f);
            See();
            Vector3 low = InWall(BreachSize.Skitter, 0.62f, 0f), high = InWall(BreachSize.Warden, 1.35f, 1.35f), big = InWall(BreachSize.Breacher, -0.75f, 0f);
            _marks.Add(MarkKind.Plaster, big + new Vector3(0.1f, 0.2f, 0f), Vector3.back, null, Vector3.one * 0.4f, Vector3.one * 0.6f);
            _marks.Add(MarkKind.Plaster, big + new Vector3(1f, 0.6f, 0f), Vector3.back, null, Vector3.one * 0.4f, Vector3.one * 0.6f);
            Enemy skitter = null;
            var holes = new[] { WallBreach.Create(_root, _fx), WallBreach.Create(_root, _fx), WallBreach.Create(_root, _fx) };
            holes[0].Open(BreachSize.Breacher, big, IntoRoom, 0f, 0.75f, 0, b => Spawn(EnemyKind.Breacher, b));
            holes[1].Open(BreachSize.Skitter, low, IntoRoom, 0f, 0.75f, 0, b => skitter = Spawn(EnemyKind.Skitter, b));
            holes[2].Open(BreachSize.Warden, high, IntoRoom, 0f, 0.75f, 0, b => Spawn(EnemyKind.Warden, b));
            yield return Run(0.55f);
            Capture("breach_1_cracks.png");
            Assert.AreEqual(2, _marks.Count);
            Assert.IsFalse(WallBreach.At(big), "the wall is gone before it broke");

            yield return Run(0.3f);
            Assert.IsNotNull(skitter, "nothing came");
            Assert.AreEqual(1, _marks.Count, "a mark hangs in the air, or the one beside the hole went too");
            Assert.IsTrue(WallBreach.At(big) && WallBreach.At(low) && WallBreach.At(high), "a hole that is no hole");
            Assert.IsFalse(WallBreach.At(big + Vector3.right * 0.75f) || WallBreach.At(low + Vector3.up * 0.4f), "the wall beside a hole is gone too");
            Assert.Greater(skitter.transform.position.z, WallZ, "it was in the room before it came through");
            Vector3 from = Eye.transform.position, dir = (skitter.transform.position - from).normalized;
            Assert.IsTrue(Physics.Raycast(from, dir, out RaycastHit hit, 20f, Layers.HitscanMask) && hit.collider.gameObject.layer == Layers.Room && WallBreach.At(hit.point),
                          "a shot at a drone in its hole meets the wall somewhere else");
            Capture("breach_2_burst.png");
            yield return Run(0.6f);
            Capture("breach_3_coming_out.png");
            yield return Run(1.6f);
            foreach (var e in _ctx.Active) e.Despawn();
            Capture("breach_4_open.png");
            Aim(new Vector3(0.62f, 1.05f, 1.75f), new Vector3(-0.85f, 0.8f, WallZ + 0.2f));
            Capture("breach_5_side.png");
            Aim(low + new Vector3(-0.35f, 0.35f, -1.05f), low + new Vector3(0f, 0f, 0.1f));
            Capture("breach_6_close.png");
            int lying = 0;
            foreach (var body in _fx.Debris.GetComponentsInChildren<Rigidbody>())
            {
                var b = body.GetComponent<MeshRenderer>().bounds;
                Assert.Greater(b.min.y, -0.05f, "a piece fell through the floor");
                if (b.min.y < 0.06f) lying++;
            }
            Assert.Greater(lying, 14, "the pieces of the wall are not on the floor");

            yield return Run(WallBreach.StaySeconds - 1f);
            Aim(new Vector3(0.1f, 1.4f, -0.5f), new Vector3(0f, 1.05f, WallZ));
            Capture("breach_7_going.png");
            yield return Run(2f);
            foreach (var h in holes) Assert.IsTrue(h.IsIdle, "the hole never closed");
            Assert.IsFalse(WallBreach.At(big));
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator ADroneClimbsOutOfTheFloor()
        {
            Aim(new Vector3(0f, 1.5f, -0.3f), new Vector3(0f, 0.1f, 1.7f));
            yield return Run(0.1f);
            See();
            var hole = WallBreach.Create(_root, _fx);
            hole.Open(BreachSize.Floor, new Vector3(0f, 0.005f, 1.7f), Quaternion.LookRotation(Vector3.up, Vector3.forward), 0f, 0.75f, 0, b => Spawn(EnemyKind.Skitter, b));
            yield return Run(0.95f);
            Capture("breach_8_floor_burst.png");
            yield return Run(0.35f);
            Capture("breach_9_floor_climbing.png");
            yield return Run(0.9f);
            foreach (var e in _ctx.Active) e.Despawn();
            Capture("breach_10_floor_open.png");
        }

        private static Vector3 InWall(BreachSize size, float x, float bottom) => new Vector3(x, bottom - WallBreach.Frame(size).yMin, WallZ - 0.005f);

        private Enemy Spawn(EnemyKind kind, WallBreach hole)
        {
            EnemyDefinition def = null;
#if UNITY_EDITOR
            def = UnityEditor.AssetDatabase.LoadAssetAtPath<EnemyDefinition>("Assets/Roomfire/Data/Enemies/" + kind + ".asset");
#endif
            Assert.IsNotNull(def, "no definition for " + kind);
            var e = Enemy.Create(def, _ctx, _root);
            _ctx.Active.Add(e);
            e.Spawn(hole.transform.position, hole.transform.rotation, 1f);
            return e;
        }

        /// <summary>The wall's colour and the white of the room, as the camera image tells them on a phone.</summary>
        private void See()
        {
            Color c = Centre();
            _fx.Colour.Set(c, Mathf.Clamp(RoomColour.Luminance(new Vector3(c.r, c.g, c.b)) * 1.25f, 0.25f, 0.85f));
            _fx.See();
        }
    }
}
