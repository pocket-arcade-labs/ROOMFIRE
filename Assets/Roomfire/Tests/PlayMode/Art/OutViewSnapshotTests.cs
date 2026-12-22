using System.Collections;
using NUnit.Framework;
using Roomfire.Core;
using Roomfire.Multiplayer;
using Roomfire.Weapons;
using UnityEngine;
using UnityEngine.TestTools;

namespace Roomfire.Tests.Art
{
    /// <summary>
    /// What a player who is down sees in the room (spec §5.5), as the game draws it: the killer's last three
    /// seconds, and the teammate being watched. Checked: the walk ends where the killer stood, a killer nobody
    /// saw leaves nothing, and a watched teammate's line stops at the wall they aim at.
    /// </summary>
    public sealed class OutViewSnapshotTests : ArtScene
    {
        private Transform _root;

        protected override void Dress(Transform root)
        {
            _root = root;
            SharedOrigin.Reset();
        }

        /// <summary>Another player, walked through the room by the poses their phone would send, 30 a second.</summary>
        private RemotePlayer Walk(int id, double seconds, System.Func<double, V3> at, V3 forward)
        {
            var p = RemotePlayer.Create(id, null, _root);
            p.SetFloor(0f);
            for (double t = 0.0; t <= seconds; t += 1.0 / 30.0)
            {
                p.History.Add(new PoseSample { Time = 100.0 + t, Position = at(t), Forward = forward });
                p.Render(100.0 + t);
            }
            return p;
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator TheKillersWalkIsDrawnInTheRoom()
        {
            Aim(new Vector3(0f, 1.45f, -0.6f), new Vector3(0.1f, 1.05f, 2.4f));
            yield return Run(0.1f);
            var view = OutView.Create(_root);
            view.ShowShot(Eye.transform);
            Assert.IsFalse(Lines(view), "something is drawn of a killer nobody saw");

            // From behind the left, round the middle of the room, to the right.
            var killer = Walk(3, 3.4, t => new V3(-1.5f + 0.75f * (float)t, 1.42f, 2.55f - 0.55f * Mathf.Sin((float)t * 1.05f)), new V3(-0.3f, 0f, -1f));
            view.Remember(killer, 0f);
            view.ShowShot(Eye.transform);
            yield return null;
            Assert.IsTrue(view.Known);
            var walk = view.transform.Find("KillerWalk").GetComponent<LineRenderer>();
            Assert.That(walk.positionCount, Is.InRange(25, PathTrail.MaxPoints));
            Vector3 end = walk.GetPosition(walk.positionCount - 1), start = walk.GetPosition(0);
            Vector3 stands = killer.DevicePosition;
            Assert.That(Vector2.Distance(new Vector2(end.x, end.z), new Vector2(stands.x, stands.z)), Is.LessThan(0.12f), "the walk does not end where they stand");
            Assert.That(end.x - start.x, Is.InRange(1.8f, 2.3f), "not their last three seconds");
            Capture("out_1_walk.png");
            view.Hide();
            Assert.IsFalse(Lines(view), "it stays after the kill-cam");
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator ATeammateIsWatchedWhereTheyStand()
        {
            Aim(new Vector3(0f, 1.45f, -0.6f), new Vector3(0.1f, 1.05f, 2.4f));
            yield return Run(0.1f);
            var wall = new GameObject("Plane") { layer = Layers.Room };
            wall.transform.SetParent(_root, false);
            wall.AddComponent<BoxCollider>().size = new Vector3(9f, 2.8f, 0.1f);
            wall.transform.position = new Vector3(0f, 1.4f, WallZ + 0.05f);
            Physics.SyncTransforms();
            var mate = Walk(2, 0.5, t => new V3(-0.7f, 1.4f, 1.7f), new V3(0.75f, -0.1f, 1f));
            var view = OutView.Create(_root);
            view.Watch(mate);
            yield return null;
            var aim = view.transform.Find("MateAim").GetComponent<LineRenderer>();
            Assert.IsTrue(aim.enabled);
            Assert.That(aim.GetPosition(1).z, Is.EqualTo(WallZ).Within(0.02f), "their line does not stop at the wall");
            Capture("out_2_watching.png");
        }

        private static bool Lines(OutView view)
        {
            foreach (var r in view.GetComponentsInChildren<Renderer>()) if (r.enabled) return true;
            return false;
        }
    }
}
