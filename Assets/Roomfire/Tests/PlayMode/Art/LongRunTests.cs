using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using Roomfire.CameraRig;
using Roomfire.Core;
using Roomfire.Enemies;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Roomfire.Tests.Art
{
    /// <summary>
    /// Defend the Room past its first waves, in the photographed room, played by somebody whose thumb is late and trembles:
    /// a wave ends for whoever shoots all of its drones, every drone that was announced comes, stays in the room and can be
    /// hit. Says how hard each wave is: they are kept alive, and it is counted how often they would have gone down.
    /// </summary>
    [PrebuildSetup(typeof(WeaponSnapshotTests))]
    public sealed class LongRunTests : PlayedGame
    {
        /// <summary>With nobody hit for this long in a wave, something keeps its last drones from being shot (s).</summary>
        private const float Stuck = 90f;
        private const float Step = 1f / 30f;

        /// <summary>Who plays.</summary>
        private sealed class Player
        {
            public string Name;
            /// <summary>The thumb does what the eye saw this long ago (s), errs by so much, and swipes at most so fast (degrees a second).</summary>
            public float Late, Tremble, Swipe;
            /// <summary>So long until a new drone is noticed (s).</summary>
            public float Notice;
            /// <summary>How much they step aside: 0 stands still, 1 keeps moving.</summary>
            public float Moves;
        }

        private static readonly Player
            Beginner = new Player { Name = "beginner", Late = 0.32f, Tremble = 2.2f, Swipe = 150f, Notice = 0.9f, Moves = 0f },
            Ordinary = new Player { Name = "ordinary", Late = 0.25f, Tremble = 1.4f, Swipe = 220f, Notice = 0.5f, Moves = 0.5f },
            Good = new Player { Name = "good", Late = 0.2f, Tremble = 0.9f, Swipe = 320f, Notice = 0.3f, Moves = 1f };

        protected override int Coarse => 40;

        private PveRun _run;
        private Enemy[] _drones;
        private readonly Dictionary<Enemy, float> _since = new Dictionary<Enemy, float>();
        private readonly Queue<Vector2> _saw = new Queue<Vector2>();
        private readonly HashSet<string> _taken = new HashSet<string>();
        private readonly List<string> _missing = new List<string>();
        private Enemy _target;
        private Vector2 _slip;
        private Vector3 _pace;
        private float _side = 1f, _flip, _fireUntil, _emptySince, _tapped;
        private bool _fires;

        [UnityTest, Timeout(900000)] public IEnumerator ABeginner() { yield return Run(Beginner, 6); }
        [UnityTest, Timeout(900000)] public IEnumerator AnOrdinaryPlayer() { yield return Run(Ordinary, 8); }
        [UnityTest, Timeout(900000)] public IEnumerator AGoodPlayer() { yield return Run(Good, 12); }

        [UnityTest, Timeout(900000)]
        public IEnumerator EveryWeapon()
        {
            yield return Enter();
            yield return Wave(Ordinary, "");
            var weapons = GameConfig.Instance.Weapons;
            foreach (var w in weapons)
            {
                _root.Weapon.Equip(w);
                typeof(PveRun).GetProperty("Wave").SetValue(_run, 4);
                yield return Wave(Ordinary, w.DisplayName);
            }
            yield return Away();
        }

        private IEnumerator Run(Player who, int waves)
        {
            yield return Enter();
            for (int i = 0; i < waves; i++) yield return Wave(who, "");
            yield return Away();
        }

        private IEnumerator Enter()
        {
            Random.InitState(7);
            Photographed();
            yield return Accept(false);
            var look = Eye.GetComponent<EditorLookCamera>();
            look.enabled = true;
            yield return Press(Labelled("home.pve"), "DEFEND THE ROOM");
            yield return InPlay();
            yield return Until(() => _root.Pve.IsPlaying && !_root.Rehearsal.Running, 30f, "the run does not start");
            _run = (PveRun)typeof(PveDirector).GetField("_run", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(_root.Pve);
            _drones = _root.Pve.GetComponentsInChildren<Enemy>(true);
            _since.Clear();
            _saw.Clear();
            _taken.Clear();
            _missing.Clear();
            _target = null;
            _pace = Vector3.zero;
            _slip = Vector2.zero;
            _fires = false;
            Time.captureDeltaTime = Step;
        }

        private IEnumerator Away()
        {
            Time.captureDeltaTime = 0f;
            Press(false);
            yield return LeaveByMenu();
            NoFaults();
            Assert.IsEmpty(_missing, "drones went without being shot");
        }

        /// <summary>From the break before a wave to the end of the wave.</summary>
        private IEnumerator Wave(Player who, string with)
        {
            var mine = PveHealth.Full;
            _run.Health = PveHealth.Full;
            int kills = _run.Kills, before = kills, most = 0, downs = 0, frames = 0, shots = 0, hits = 0, outside = 0;
            float lost = 0f, least = PveHealth.Max, quiet = 0f, took = 0f, farthest = 0f;
            void Shot(Weapons.ShotEvent e)
            {
                shots++;
                if (e.Hit && e.HitCollider != null && e.HitCollider.gameObject.layer == Layers.Enemy) hits++;
            }
            Gun.Fired += Shot;
            double began = Time.realtimeSinceStartupAsDouble;
            bool on = _run.Phase == PvePhase.Wave;
            int wave = on ? _run.Wave : _run.Wave + 1;
            while (!on || _run.Phase == PvePhase.Wave)
            {
                on |= _run.Phase == PvePhase.Wave;
                yield return null;
                float dt = Time.deltaTime;
                float hurt = PveHealth.Max - _run.Health.Current;
                _run.Health = PveHealth.Full;
                if (hurt > 0f)
                {
                    lost += hurt;
                    mine.Damage(hurt);
                    least = Mathf.Min(least, mine.Current);
                    if (mine.IsDead) { downs++; mine = PveHealth.Full; }
                }
                mine.Tick(dt);
                if (on)
                {
                    took += dt;
                    frames++;
                    quiet += dt;
                }
                if (_run.Kills > before) quiet = 0f;
                before = _run.Kills;
                int alive = 0;
                foreach (var e in _drones)
                {
                    if (!e.IsAlive) { _since.Remove(e); continue; }
                    alive++;
                    if (!_since.ContainsKey(e)) _since[e] = Time.time;
                    if (Time.time - _since[e] < 3f) continue; // on its way out of the wall
                    float behind = Behind(e.transform.position);
                    if (behind < 0.05f) continue;
                    outside++;
                    farthest = Mathf.Max(farthest, behind);
                }
                most = Mathf.Max(most, alive);
                if (quiet > Stuck) Fail("wave " + wave + " does not end: " + Drones());
                Play(who, dt);
                Look(wave, alive);
            }
            Gun.Fired -= Shot;
            Debug.Log("[waves] " + who.Name + (with == "" ? "" : " with " + with) + ", wave " + wave + ": " + took.ToString("0") + " s, " + (_run.Kills - kills) + " of " +
                      WaveRules.EnemyCount(wave) + " shot, " + most + " at once, lost " + lost.ToString("0") + " HP, least " + least.ToString("0") + ", down " + downs + " times, " +
                      shots + " shots, " + (shots > 0 ? 100 * hits / shots : 0) + " % on a drone" +
                      (outside > 0 ? ", BEHIND A WALL in " + outside + " pictures, up to " + farthest.ToString("0.00") + " m" : "") +
                      "; a picture took " + ((Time.realtimeSinceStartupAsDouble - began) * 1000.0 / Mathf.Max(1, frames)).ToString("0.0") + " ms");
            if (_run.Kills - kills != WaveRules.EnemyCount(wave)) _missing.Add("wave " + wave);
        }

        /// <summary>How far behind the nearest wall a place is (m); less than nothing for one in the room.</summary>
        private float Behind(Vector3 place)
        {
            float most = -10f;
            foreach (var wall in _root.Scanner.Walls)
                if (Mathf.Abs(Vector3.Dot(place - wall.Center, wall.Right)) < wall.HalfWidth) most = Mathf.Max(most, -Vector3.Dot(place - wall.Center, wall.Normal));
            return most;
        }

        private string Drones()
        {
            var say = new StringBuilder();
            foreach (var e in _drones)
                if (e.IsAlive) say.Append(e.Kind).Append(" at ").Append(e.transform.position.ToString("0.00")).Append(" with ").Append(e.Health.ToString("0")).Append(" HP; ");
            return say.Append("the player at ").Append(Eye.position.ToString("0.00")).Append(" looks ").Append(Eye.forward.ToString("0.00")).ToString();
        }

        /// <summary>One picture of each of these: the first Warden, the first Breacher near, and a crowd.</summary>
        private void Look(int wave, int alive)
        {
            foreach (var e in _drones)
            {
                if (!e.IsAlive || Time.time - _since[e] < 2f) continue;
                Vector3 at = _root.Rig.WorldCamera.WorldToViewportPoint(e.transform.position);
                if (at.z < 0f || at.x < 0.3f || at.x > 0.7f || at.y < 0.25f || at.y > 0.8f) continue;
                if (e.Kind == EnemyKind.Warden && at.z < 2.6f) Take("waves_warden");
                if (e.Kind == EnemyKind.Breacher && at.z < 2.2f) Take("waves_breacher");
                if (alive >= 5) Take("waves_crowd_" + wave);
            }
        }

        private void Take(string name)
        {
            if (_taken.Add(name)) Picture(name + ".png");
        }

        // ------------------------------------------------------------------ the thumbs

        private void Play(Player who, float dt)
        {
            Enemy best = null;
            float soonest = float.MaxValue;
            foreach (var e in _drones)
            {
                if (!e.IsAlive || Time.time - _since[e] < who.Notice) continue;
                float due = Due(e, who) - (e == _target ? 0.5f : 0f);
                if (due >= soonest) continue;
                soonest = due;
                best = e;
            }
            _target = best;

            // The eye: how far the crosshair is from it. The thumb follows what was seen a moment ago, and slips.
            Vector2 off = Vector2.zero;
            float half = 0f, far = 0f;
            if (_target != null)
            {
                Vector3 way = _target.transform.position - Eye.position;
                far = way.magnitude;
                half = AimHelp.Half(_target.Radius, far);
                Vector3 to = Quaternion.LookRotation(way).eulerAngles, now = Eye.eulerAngles;
                off = new Vector2(Mathf.DeltaAngle(now.y, to.y), Mathf.DeltaAngle(now.x, to.x));
            }
            _saw.Enqueue(off);
            Vector2 seen = _saw.Peek();
            while (_saw.Count > Mathf.RoundToInt(who.Late / dt)) seen = _saw.Dequeue();
            float keeps = Mathf.Exp(-dt / 0.23f);
            _slip = _slip * keeps + new Vector2(Normal(), Normal()) * Mathf.Sqrt(1f - keeps * keeps);
            Vector2 thumb = seen * 3.2f;
            if (_target != null) thumb += _slip * (who.Tremble * 0.9f * (3f + 0.25f * thumb.magnitude));
            thumb = Vector2.ClampMagnitude(thumb, who.Swipe);
            _root.Rig.Look.Turn(thumb * dt / 0.11f);

            // FIRE while the crosshair seems to be on it, and a little longer.
            if (_target != null && seen.magnitude < half + 1.5f) _fireUntil = Time.time + 0.15f;
            bool fire = Time.time < _fireUntil && !Gun.IsReloading && Gun.AmmoInMag > 0;
            if (Gun.Stats.FireMode != FireMode.Auto) // a finger that taps
            {
                fire &= Time.time - _tapped > 0.18f;
                if (fire) _tapped = Time.time;
            }
            if (Gun.AmmoInMag > 0) _emptySince = Time.time;
            if (Time.time - _emptySince > who.Notice || _target == null && Gun.AmmoInMag < Gun.Stats.MagazineSize * 2 / 3) _root.Input.QueueReload();
            Press(fire);

            // The feet: aside while somebody shoots, away from what strikes, and back to the middle.
            if (Time.time > _flip)
            {
                _side = -_side;
                _flip = Time.time + Random.Range(0.7f, 1.6f);
            }
            Vector3 step = Vector3.zero;
            foreach (var e in _drones)
            {
                if (!e.IsAlive) continue;
                Vector3 from = Flat(Eye.position - e.transform.position);
                if (e.Kind == EnemyKind.Warden) step += Flat(Eye.right).normalized * (_side * 0.5f);
                else if (e.Kind == EnemyKind.Breacher && from.magnitude < 2f) step += from.normalized + Flat(Eye.right).normalized * _side;
            }
            step = Vector3.ClampMagnitude(step, 1f) * who.Moves - Flat(Eye.localPosition) * (0.25f * who.Moves);
            _pace = Vector3.Lerp(_pace, Vector3.ClampMagnitude(step, 1f) * 1.9f, 1f - Mathf.Exp(-14f * dt));
            Eye.localPosition = PhotoRoom.Within(Eye.localPosition + _pace * dt);
        }

        /// <summary>How soon it has to be dealt with (s): when it is there, and how long the way to it is for the thumb.</summary>
        private float Due(Enemy e, Player who)
        {
            Vector3 way = e.transform.position - Eye.position;
            float far = Flat(way).magnitude, turn = Vector3.Angle(Eye.forward, way) / who.Swipe;
            return turn + (e.Kind == EnemyKind.Skitter ? Mathf.Max(0f, far - 0.45f) / 1.6f : e.Kind == EnemyKind.Breacher ? Mathf.Max(0f, far - 1.1f) : 1.5f);
        }

        private void Press(bool fire)
        {
            if (fire == _fires) return;
            _fires = fire;
            Hold(fire);
        }

        private static float Normal() => Mathf.Sqrt(-2f * Mathf.Log(Mathf.Max(1e-6f, Random.value))) * Mathf.Cos(2f * Mathf.PI * Random.value);

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);
    }
}
