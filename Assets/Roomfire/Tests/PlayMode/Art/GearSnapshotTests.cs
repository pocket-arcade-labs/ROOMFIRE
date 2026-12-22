using System.Collections;
using NUnit.Framework;
using Roomfire.Core;
using Roomfire.Effects;
using Roomfire.Multiplayer;
using Roomfire.UI;
using Roomfire.Weapons;
using UnityEngine;
using UnityEngine.TestTools;

namespace Roomfire.Tests.Art
{
    /// <summary>
    /// What stands in the room in a match (DECISIONS 142), as the game draws it: the turret from its fall to its
    /// end, the flags, a fallen player's tags, the charge and its blast.
    /// Checked: everything rests on the floor, the turret turns its gun on its target and fires at the host's
    /// rate, a shot at it lands on its armour, and it is gone, in pieces on the floor, when its time is over.
    /// </summary>
    public sealed class GearSnapshotTests : ArtScene
    {
        private Transform _root;
        private ImpactFx _fx;
        private ImpactDecals _marks;

        protected override void Dress(Transform root)
        {
            _root = root;
            SharedOrigin.Reset();
            _marks = ImpactDecals.Create(root);
            _fx = ImpactFx.Create(root);
            _fx.FloorY = 0f;
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator TheTurretStandsAimsFiresAndFallsApart()
        {
            var eye = new Vector3(0.35f, 1.45f, -0.35f);
            var place = new V3(-0.15f, 0f, 1.35f);
            Aim(eye, new Vector3(-0.1f, 0.4f, 1.6f));
            yield return Run(0.1f);
            See();
            var turret = SentryView.Create(_root, _fx);
            Assert.IsNotNull(turret, "no turret: ProjectSetup made no GearArt, or its model is missing");
            Assert.IsTrue(turret.IsIdle);
            turret.Deploy(1, Team.Alpha, place, 200f, true, ColorScheme.AllyColor);
            var target = new Vector3(1.05f, 1.25f, 2.9f);
            turret.Look(true, target, false);
            yield return Run(0.3f);
            Capture("gear_1_falling.png");
            yield return Run(0.2f);
            Capture("gear_2_landed.png");
            Bounds body = Around(turret.transform);
            Assert.That(body.min.y, Is.EqualTo(0f).Within(0.012f), "the turret does not stand on the floor");
            Assert.That(body.size.y, Is.InRange(0.45f, 0.75f));
            Assert.AreEqual(0, turret.Shots, "it fires before the host does");
            yield return Run((float)Sentry.DeploySeconds - 0.5f + (float)Sentry.ShotInterval * 4f + 0.1f);
            Assert.That(turret.Shots, Is.InRange(4, 5), "shots in four intervals");
            Vector3 way = target - turret.MuzzleAt;
            Assert.That(Vector3.Angle(turret.Aim, way), Is.LessThan(6f), "it does not look down its barrel at its target");
            int before = turret.Shots;
            for (int i = 0; i < 20 && turret.Shots == before; i++) yield return null;
            Capture("gear_3_firing.png");
            Aim(new Vector3(0.55f, 0.75f, 0.72f), new Vector3(-0.1f, 0.38f, 1.4f));
            for (int i = 0; i < 20 && turret.Shots == before + 1; i++) yield return null;
            Capture("gear_4_close.png");

            turret.Look(false, default, false);
            yield return Run(0.6f);
            int marks = _marks.Count;
            Vector3 from = Eye.transform.position, dir = (turret.transform.position + Vector3.up * 0.43f - from).normalized;
            Assert.IsTrue(Physics.Raycast(from, dir, out RaycastHit hit, 5f, Layers.HitscanMask) && hit.collider.GetComponent<SentryView>() == turret, "a shot goes through the turret");
            turret.OnHit(new HitInfo { WeaponId = WeaponCatalog.CorvinRifle, Point = hit.point, Normal = hit.normal, Direction = dir, Distance = hit.distance, Damage = 10f, Pellets = 1 });
            Assert.AreEqual(marks + 1, _marks.Count, "no mark on its armour");
            yield return Run(0.2f);
            Capture("gear_5_hit.png");

            Aim(eye, new Vector3(-0.1f, 0.4f, 1.6f));
            yield return Run((float)Killstreaks.SentrySeconds - 4f);
            for (int i = 0; i < 240 && !turret.IsIdle; i++) yield return null;
            Assert.IsTrue(turret.IsIdle, "it stands there after its time");
            yield return Run(0.1f);
            Capture("gear_6_falls_apart.png");
            yield return Run(1.6f);
            Capture("gear_7_pieces.png");
            int lying = 0;
            foreach (var piece in _fx.Debris.GetComponentsInChildren<Rigidbody>())
                if (piece.GetComponent<MeshRenderer>().bounds.min.y < 0.06f) lying++;
            Assert.GreaterOrEqual(lying, 3, "its parts are not on the floor");
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator FlagsTagsAndTheChargeStandInTheRoom()
        {
            Aim(new Vector3(0f, 1.45f, -0.5f), new Vector3(0f, 0.95f, 2f));
            yield return Run(0.1f);
            See();
            var props = ObjectiveProps.Create(_root, _fx);
            Assert.IsNotNull(props, "no objects: ProjectSetup made no GearArt, or their model is missing");
            Quaternion facing = Quaternion.LookRotation(Vector3.back);
            Vector3 mine = new Vector3(-0.95f, 0f, 1.9f), theirs = new Vector3(1.35f, 0f, 2.3f), zone = new Vector3(0.35f, 0f, 2.75f);
            props.ShowStand(0, mine, facing);
            props.ShowFlag(0, mine, facing, ColorScheme.AllyColor, FlagMark.Ally);
            props.ShowStand(1, theirs, facing);
            props.ShowFlag(1, new Vector3(0.75f, 0f, 1.75f), facing * Quaternion.Euler(26f, 0f, 0f), ColorScheme.EnemyColor, FlagMark.Enemy);
            props.ShowStand(2, zone, facing);
            props.ShowFlag(2, zone, facing, MpFlow.ColorOf(Team.None), FlagMark.B);
            yield return Run(0.4f);
            Assert.That(Around(props.transform).min.y, Is.EqualTo(0f).Within(0.02f), "a flag's foot is off the floor");
            Capture("gear_8_flags.png");
            Aim(new Vector3(-0.62f, 1.42f, 0.95f), new Vector3(-0.72f, 1.36f, 1.9f));
            Capture("gear_9_cloth.png");

            for (int i = 0; i < ObjectiveProps.Flags; i++) props.HideFlag(i);
            Aim(new Vector3(0f, 1.25f, 0.2f), new Vector3(0f, 0.86f, 1.2f));
            props.ShowTag(0, new Vector3(-0.17f, 0.9f, 1.05f), 205f, ColorScheme.EnemyColor);
            props.ShowTag(1, new Vector3(0.19f, 0.9f, 1.15f), 140f, ColorScheme.AllyColor);
            yield return Run(0.1f);
            Bounds tag = Around(props.transform);
            Assert.That(tag.center.y, Is.EqualTo(0.9f).Within(0.05f), "the tags do not turn about their middle");
            Capture("gear_10_tags.png");
            props.HideTagsFrom(0);

            Vector3 site = new Vector3(0f, 0f, 1.35f);
            Aim(new Vector3(0.28f, 0.72f, 0.72f), new Vector3(0f, 0.08f, 1.35f));
            props.SetDown(site, facing, 1f);
            yield return Run(0.1f);
            Assert.That(Around(props.transform).min.y, Is.EqualTo(0f).Within(0.012f), "the charge does not lie on the floor");
            props.Tick(site, facing, 30f);
            Capture("gear_11_charge.png");
            Assert.Greater(ObjectiveProps.BeepSeconds(30f), ObjectiveProps.BeepSeconds(8f), "it does not beep faster as its time runs out");
            Aim(new Vector3(0f, 1.45f, -0.75f), new Vector3(0f, 0.55f, 1.5f));
            int marks = _marks.Count;
            props.GoOff();
            yield return Run(0.07f);
            Capture("gear_12_blast.png");
            yield return Run(0.5f);
            Capture("gear_13_smoke.png");
            Assert.Greater(_marks.Count, marks, "no soot on the floor");
            yield return Run(3f);
            Capture("gear_14_scorch.png");
        }

        /// <summary>The bounds of what is drawn under <paramref name="t"/>, contact shadows and lines left out.</summary>
        private static Bounds Around(Transform t)
        {
            Bounds all = default;
            bool any = false;
            foreach (var r in t.GetComponentsInChildren<MeshRenderer>())
            {
                if (r.name == "BlobShadow") continue;
                var mesh = r.GetComponent<MeshFilter>().sharedMesh;
                var at = r.name == "Cloth" ? new Bounds(r.transform.position, Vector3.zero) : r.bounds;
                if (mesh == null) continue;
                if (any) all.Encapsulate(at);
                else all = at;
                any = true;
            }
            Assert.IsTrue(any, "nothing is drawn under " + t.name);
            return all;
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
