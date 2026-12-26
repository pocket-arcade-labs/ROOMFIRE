using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using NUnit.Framework.Interfaces;
using NUnit.Framework.Internal;
using Roomfire.CameraRig;
using Roomfire.Core;
using Roomfire.Enemies;
using Roomfire.Tests.UiV2;
using Roomfire.UI;
using Roomfire.UI.V2;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Roomfire.Tests.Art
{
    /// <summary>
    /// Defend the Room past its first waves, in the photographed room, played by somebody whose thumb is late and trembles:
    /// a wave ends for whoever shoots all of its drones, every drone that was announced comes, stays in the room and can be
    /// hit. Says how hard each wave is: they are kept alive, and it is counted how often they would have gone down.
    /// The normal test runs play waves 1, 4 and 8; the rest is asked for by name ("[tests LongRunTests]" in a push).
    /// </summary>
    [PrebuildSetup(typeof(WeaponSnapshotTests))]
    public sealed partial class LongRunTests : PlayedGame
    {
        /// <summary>With nobody hit for this long in a wave, something keeps its last drones from being shot (s).</summary>
        private const float Stuck = 90f;
        private const float Step = 1f / 20f;

        /// <summary>Who plays.</summary>
        private sealed class Player
        {
            public string Name;
            /// <summary>So long until the thumb answers (s), how firmly it closes in (1/s), how far beside the drone it wanders (degrees), and its fastest swipe (degrees a second).</summary>
            public float Late, Firm, Slips, Swipe;
            /// <summary>So long until a new drone is noticed (s).</summary>
            public float Notice;
            /// <summary>How much they step aside: 0 stands still, 1 keeps moving.</summary>
            public float Moves;
            /// <summary>So long until the thumb is as fast as it wants to be (s).</summary>
            public float Eases;
        }

        private static readonly Player
            Beginner = new Player { Name = "beginner", Late = 0.35f, Firm = 3.5f, Slips = 7f, Swipe = 150f, Notice = 0.9f, Moves = 0f },
            Ordinary = new Player { Name = "ordinary", Late = 0.25f, Firm = 5f, Slips = 4.5f, Swipe = 220f, Notice = 0.5f, Moves = 0.5f },
            Good = new Player { Name = "good", Late = 0.2f, Firm = 7f, Slips = 2.5f, Swipe = 320f, Notice = 0.3f, Moves = 1f };

        /// <summary>
        /// What nine of ten pictures may cost a phone; measured in the built game: half of them 51 draws, the dearest about 90.
        /// A single one may cost twice that: the dearest of thousands is another in every run (DECISIONS 212).
        /// </summary>
        private const int MostDraws = 160;
        private const float MostCover = 8f;

        protected override int Coarse => 40;

        private PveRun _run;
        private Enemy[] _drones;
        private readonly Dictionary<Enemy, float> _since = new Dictionary<Enemy, float>();
        private readonly HashSet<string> _taken = new HashSet<string>();
        private readonly List<string> _missing = new List<string>(), _dear = new List<string>();
        private Enemy _target;
        private Component _at;
        private Vector2 _slip, _way, _goes, _swing;
        private Vector3 _pace;
        private float _side = 1f, _flip, _fireUntil, _emptySince, _tapped, _from;
        private bool _fires;
        private Vector3Int _cost; // draws, triangles, shadow casters
        private readonly Vector3Int[] _three = new Vector3Int[3];
        private readonly List<int> _each = new List<int>();
        private int _turn;
        private float _cover;
        private ParticleSystem[] _clouds;
        private readonly ParticleSystem.Particle[] _puffs = new ParticleSystem.Particle[256];

        [UnityTest, Timeout(900000)]
        public IEnumerator LaterWaves()
        {
            yield return Enter();
            yield return Wave(Good, "");
            var news = Named("pve-news");
            yield return Until(() => news.resolvedStyle.opacity > 0.99f, 20f, "nobody says what a Warden is, before the first one comes");
            Assert.AreEqual("WARDEN", Text("pve-news-name"));
            Picture("waves_news.png");
            Next(4);
            yield return Wave(Good, "");
            Assert.Less(news.resolvedStyle.opacity, 0.01f, "the Warden's introduction stays through a wave");
            Next(8);
            yield return Wave(Good, "");
            yield return Away();
        }

        [UnityTest, Timeout(900000), ByName] public IEnumerator ABeginner() { yield return Run(Beginner, 4); }
        [UnityTest, Timeout(900000), ByName] public IEnumerator AnOrdinaryPlayer() { yield return Run(Ordinary, 7); }
        [UnityTest, Timeout(900000), ByName] public IEnumerator AGoodPlayer() { yield return Run(Good, 8); }

        /// <summary>
        /// The game's pictures for both stores (docs/store/README.md): the menus, Cam Mode and the waves in the virtual room,
        /// as a phone shows them, each moment in every shape that is asked for. Somebody picks the best of them.
        /// </summary>
        [UnityTest, Timeout(1800000), ByName]
        public IEnumerator ForTheStores()
        {
            Random.InitState(7);
            Photographed();
            yield return Accept(false);
            AsOnAPhone();
            yield return Keep("home");
            Menu.State.Mode = GameModeKind.CaptureTheFlag; // two teams and a flag on its way: the most to see
            Menu.Show(RfMenu.Modes);
            yield return At(RfMenu.Modes);
            yield return Wait(1f);
            yield return Keep("modes", true);
            Menu.Show(RfMenu.Home);
            yield return At(RfMenu.Home);
            yield return Press(Labelled("home.change_weapon"), "CHANGE WEAPON");
            yield return At(RfMenu.Armoury);
            yield return Wait(1f);
            yield return Keep("armoury", true);
            yield return Back();
            yield return At(RfMenu.Home);

            yield return Press(Labelled("home.cam"), "CAM MODE");
            yield return InPlay();
            yield return Until(() => !_root.Rehearsal.Running, 30f, "the rehearsal does not end");
            yield return Until(() => !Shown(Named("toast")), 20f, "the first line stays");
            yield return Keep("cam_1");
            Gun.Fired += _ => _shotIn = Time.frameCount;
            var ways = new[] { 14f, 52f, -100f }; // the wall in the sun, the lamp, the front door
            for (int i = 2; i < 5; i++)
            {
                Eye.rotation = Quaternion.Euler(4f, ways[i - 2], 0f);
                yield return Wait(0.5f);
                Hold(true);
                int left = Gun.AmmoInMag - 3 * i;
                yield return Until(() => Gun.AmmoInMag <= left && _shotIn == Time.frameCount, 10f, "nothing is fired");
                yield return Keep("cam_" + i, i == 2);
                Hold(false);
                yield return Wait(0.5f);
            }
            yield return LeaveByMenu();
            yield return At(RfMenu.Home);

            yield return Begin();
            _forTheStores = true;
            var weapons = GameConfig.Instance.Weapons;
            _root.Weapon.Equip(weapons[WeaponCatalog.HaldenSmg - 1]);
            yield return Wave(Good, "");
            foreach (int weapon in new[] { WeaponCatalog.CorvinRifle, WeaponCatalog.BastionShotgun })
            {
                _root.Weapon.Equip(weapons[weapon - 1]);
                Next(4);
                yield return Wave(Good, "");
            }
            _root.Weapon.Equip(weapons[WeaponCatalog.MorrowLmg - 1]);
            Next(8);
            yield return Wave(Good, "");
            _forTheStores = false;
            Time.captureDeltaTime = 0f;
            Press(false);
            yield return LeaveByMenu();
            NoFaults();
        }

        /// <summary>What a phone has and the engine's own window has not: the move stick, the choice of the room, a logo of its size.</summary>
        private void AsOnAPhone()
        {
            _root.Hud.MoveByFinger(_root.Rig.Look.Turn);
            typeof(HudController).GetField("_shownStick", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_root.Hud, true);
            Named("hud").AddToClassList("rf-walks");
            Menu.State.NoRoomChoice = false;
            Menu.State.VirtualRoom = true;
            Menu.State.Logo = Recording.LogoRasterizer.Render(Mathf.RoundToInt(430f * UiScale.Of(Phones[0].x, Phones[0].y)));
            Menu.Refresh();
        }

        /// <summary>
        /// What the stores ask for: Apple the widest iPhone's screen, Google 16:9; and Google from April 2027 on phones that
        /// fold as well: unfolded to a square and to 4:3, and the outside of the latter.
        /// </summary>
        private static readonly Vector2Int[] Phones = { new Vector2Int(2868, 1320), new Vector2Int(1920, 1080) },
                                             Folding = { new Vector2Int(2106, 2106), new Vector2Int(2688, 2016), new Vector2Int(2016, 1260) };
        private readonly Dictionary<string, int> _keeps = new Dictionary<string, int>();
        private bool _forTheStores;
        private int _shotIn;
        private float _kept;

        /// <summary>A moment that shows what the game is: a shot has just been fired at what is in the middle, or a drone comes through the wall there.</summary>
        private IEnumerator Moment()
        {
            if (Time.time < _kept + 1.5f) yield break;
            bool shot = _shotIn == Time.frameCount;
            int seen = 0;
            string what = null;
            foreach (var e in _drones)
            {
                if (!e.IsAlive) continue;
                Vector3 at = _root.Rig.WorldCamera.WorldToViewportPoint(e.transform.position);
                if (at.z < 0.8f || at.z > 4.5f || at.x < 0.12f || at.x > 0.88f || at.y < 0.15f || at.y > 0.85f) continue;
                seen++;
                if (at.x < 0.3f || at.x > 0.6f || at.y < 0.3f || at.y > 0.75f) continue;
                float since = Time.time - _since[e];
                if (shot && e.Kind == EnemyKind.Breacher && at.z > 1.5f && at.z < 2.6f) what = "breacher";
                else if (what == null && since > 0.7f && since < 2.2f && at.z < 3.2f) what = "wall";
                else if (what == null && shot && e.Kind == EnemyKind.Warden && at.z < 2.6f) what = "warden";
            }
            if (shot && seen >= 3) what = "crowd";
            if (what == null) yield break;
            _keeps.TryGetValue(what, out int n);
            if (n >= 3) yield break;
            _keeps[what] = ++n;
            _kept = Time.time;
            yield return Keep(what + "_" + n, n < 3 && (what == "wall" || what == "breacher"));
        }

        /// <summary>The game stands still, and its screen gets the one shape after the other.</summary>
        private IEnumerator Keep(string name, bool folding = false)
        {
            float pace = Time.timeScale;
            Time.timeScale = 0f;
            yield return null; // the flash of a shot just fired is there now, for one picture (Weapons.WeaponEffects): it is held
            var effects = _root.Weapon.Effects;
            effects.enabled = false;
            int wide = Width, high = Height;
            var shapes = new List<Vector2Int>(Phones);
            if (folding) shapes.AddRange(Folding);
            foreach (var shape in shapes)
            {
                Shape(shape.x, shape.y);
                for (int i = 0; i < 5; i++) yield return null; // the menus' places, and the weapon's
                var seen = See();
                UiV2SnapshotTests.Print("store_" + name + "_" + shape.x + ".jpg", seen.EncodeToJPG(90));
                Object.Destroy(seen);
            }
            Shape(wide, high);
            effects.enabled = true;
            Time.timeScale = pace;
        }

        [UnityTest, Timeout(900000), ByName]
        public IEnumerator EveryWeapon()
        {
            yield return Enter();
            yield return Wave(Ordinary, "");
            var weapons = GameConfig.Instance.Weapons;
            foreach (var w in weapons)
            {
                _root.Weapon.Equip(w);
                Next(5);
                yield return Wave(Ordinary, w.DisplayName);
            }
            yield return Away();
        }

#if UNITY_EDITOR
        /// <summary>Stops the game in the crowd of the eighth wave and takes away one part of the picture after the other: what is left says what the part costs.</summary>
        [UnityTest, Timeout(900000), ByName]
        public IEnumerator WhatAPictureIsMadeOf()
        {
            yield return Enter();
            yield return Wave(Good, "");
            Next(8);
            int alive = 0;
            for (float left = 40f; left > 0f && alive < 6; left -= Time.deltaTime)
            {
                yield return null;
                _run.Health = PveHealth.Full;
                alive = 0;
                foreach (var e in _drones)
                {
                    if (!e.IsAlive) { _since.Remove(e); continue; }
                    if (!_since.ContainsKey(e)) _since[e] = Time.time;
                    alive++;
                }
                Aim(Beginner, Time.deltaTime);
            }
            Time.timeScale = 0f;
            Debug.Log("[draws] stopped with " + alive + " drones; " + Clouds());
            int all = 0;
            yield return Count("everything", n => all = n);
            var docs = new List<UIDocument>(Object.FindObjectsByType<UIDocument>(FindObjectsSortMode.None));
            var cams = Camera.allCameras;
            foreach (var d in docs) Hide(d, true);
            yield return Count("no screens", _ => { });
            foreach (var cam in cams) cam.enabled = false;
            yield return Count("no screens, no cameras", _ => { });
            foreach (var d in docs) Hide(d, false);
            yield return Count("only screens", _ => { });
            foreach (var cam in cams) cam.enabled = true;
            yield return Count("everything again", n => all = n);
            foreach (var r in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (!r.enabled || !r.isVisible) continue;
                r.enabled = false;
                int without = 0;
                yield return Count(null, n => without = n);
                r.enabled = true;
                if (all - without > 1) Debug.Log("[draws] " + r.GetType().Name + " " + r.name + " (" + r.sharedMaterial?.shader.name + "): " + (all - without));
            }
            foreach (var d in docs) yield return Open(d.rootVisualElement, all, d.name, 0);
            Time.timeScale = 1f;
            yield return Away();
        }

        private static void Hide(UIDocument doc, bool hide)
        {
            if (doc.rootVisualElement != null) doc.rootVisualElement.style.visibility = hide ? Visibility.Hidden : StyleKeyword.Null;
        }

        private static string Clouds()
        {
            var say = new StringBuilder();
            foreach (var p in Object.FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None))
                if (p.particleCount > 0) say.Append(p.name).Append(' ').Append(p.particleCount).Append(", ");
            return say.ToString();
        }

        /// <summary>The draws of the cheapest picture of some: now and then one costs more, whatever is in it.</summary>
        private static IEnumerator Count(string what, System.Action<int> got)
        {
            var each = new List<int>();
            for (int i = 0; i < 3; i++) yield return null;
            for (int i = 0; i < (what == null ? 6 : 60); i++)
            {
                yield return null;
                each.Add(UnityEditor.UnityStats.drawCalls);
            }
            if (what != null)
            {
                var say = new StringBuilder();
                foreach (int n in each) say.Append(n).Append(' ');
                Debug.Log("[draws] " + what + ": " + say + "; batches " + UnityEditor.UnityStats.batches + ", passes " + UnityEditor.UnityStats.setPassCalls + ", triangles " + UnityEditor.UnityStats.triangles);
            }
            each.Sort();
            got(each[0]);
        }

        private static IEnumerator Open(VisualElement e, int all, string name, int depth)
        {
            if (e == null || e.resolvedStyle.display == DisplayStyle.None) yield break;
            var was = e.style.display;
            e.style.display = DisplayStyle.None;
            int without = 0;
            yield return Count(null, n => without = n);
            e.style.display = was;
            yield return null;
            if (all - without < 4) yield break;
            Debug.Log("[draws] " + new string('.', depth * 2) + name + " " + string.Join(".", e.GetClasses()) + ": " + (all - without) + ", " + e.Query().ToList().Count + " elements, " +
                      e.worldBound.width.ToString("0") + "x" + e.worldBound.height.ToString("0") + ", opacity " + e.resolvedStyle.opacity.ToString("0.00"));
            if (depth >= 7) yield break;
            foreach (var child in new List<VisualElement>(e.hierarchy.Children())) yield return Open(child, all, child.name + ":" + child.GetType().Name, depth + 1);
        }
#endif

        /// <summary>Minutes of play: only when the tests are asked for by this class's name.</summary>
        [System.AttributeUsage(System.AttributeTargets.Method)]
        private sealed class ByNameAttribute : NUnitAttribute, IApplyToTest
        {
            public void ApplyToTest(Test test)
            {
                if (System.Environment.CommandLine.Contains(nameof(LongRunTests))) return;
                test.RunState = RunState.Ignored;
                test.Properties.Set(PropertyNames.SkipReason, "minutes of play: only when asked for by name");
            }
        }

        /// <summary>In the break: the wave that comes next.</summary>
        private void Next(int wave) => typeof(PveRun).GetProperty("Wave").SetValue(_run, wave - 1);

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
            yield return Begin();
        }

        private IEnumerator Begin()
        {
            Menu.State.AimHelp = false; // how well they aim is said by the player, as with a phone that is itself the sight
            Eye.GetComponent<EditorLookCamera>().enabled = true;
            yield return Press(Labelled("home.pve"), "DEFEND THE ROOM");
            yield return InPlay();
            yield return Until(() => _root.Pve.IsPlaying && !_root.Rehearsal.Running, 30f, "the run does not start");
            _run = (PveRun)typeof(PveDirector).GetField("_run", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(_root.Pve);
            _drones = _root.Pve.GetComponentsInChildren<Enemy>(true);
            _since.Clear();
            _taken.Clear();
            _missing.Clear();
            _dear.Clear();
            _target = null;
            _at = null;
            _pace = Vector3.zero;
            _slip = _goes = _swing = Vector2.zero;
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
            Assert.IsEmpty(_dear, "too much for a phone to draw");
        }

        /// <summary>From the break before a wave to the end of the wave.</summary>
        private IEnumerator Wave(Player who, string with)
        {
            var mine = PveHealth.Full;
            _run.Health = PveHealth.Full;
            int kills = _run.Kills, before = kills, most = 0, downs = 0, frames = 0, shots = 0, hits = 0, outside = 0;
            float lost = 0f, least = PveHealth.Max, quiet = 0f, took = 0f, farthest = 0f;
            var mark = (UI.HitMarker)Named("pve-hitmarker");
            var marks = new int[3];
            void Shot(Weapons.ShotEvent e)
            {
                shots++;
                _shotIn = Time.frameCount;
                if (e.Hit && e.HitCollider != null && e.HitCollider.gameObject.layer == Layers.Enemy) hits++;
            }
            Gun.Fired += Shot;
            double began = Time.realtimeSinceStartupAsDouble;
            _cost = Vector3Int.zero;
            _cover = 0f;
            _each.Clear();
            _clouds = System.Array.FindAll(Object.FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None),
                                           c => c.GetComponent<ParticleSystemRenderer>().renderMode != ParticleSystemRenderMode.Mesh);
            bool on = _run.Phase == PvePhase.Wave;
            int wave = on ? _run.Wave : _run.Wave + 1;
            while (!on || _run.Phase == PvePhase.Wave)
            {
                on |= _run.Phase == PvePhase.Wave;
                yield return null;
                float dt = Time.deltaTime;
                bool theirs = _directs != null && _run.Health.Current > 30f; // on film the health is the player's own, as long as it lasts
                float hurt = theirs ? 0f : PveHealth.Max - _run.Health.Current;
                if (!theirs) _run.Health = PveHealth.Full;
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
                if (mark.Shown != null) marks[(int)mark.Shown]++;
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
                Weigh();
                Aim(who, dt);
                Look(wave, alive);
                if (_forTheStores) yield return Moment();
                _directs?.Invoke();
            }
            Gun.Fired -= Shot;
            Debug.Log("[waves] " + who.Name + (with == "" ? "" : " with " + with) + ", wave " + wave + ": " + took.ToString("0") + " s, " + (_run.Kills - kills) + " of " +
                      WaveRules.EnemyCount(wave) + " shot, " + most + " at once, lost " + lost.ToString("0") + " HP, least " + least.ToString("0") + ", down " + downs + " times, " +
                      shots + " shots, " + (shots > 0 ? 100 * hits / shots : 0) + " % on a drone, marked solid in " + marks[0] + " pictures, hollow in " + marks[1] + ", as destroyed in " + marks[2] +
                      (outside > 0 ? ", BEHIND A WALL in " + outside + " pictures, up to " + farthest.ToString("0.00") + " m" : "") +
                      "; a picture took " + ((Time.realtimeSinceStartupAsDouble - began) * 1000.0 / Mathf.Max(1, frames)).ToString("0.0") + " ms");
            _each.Sort();
            int often = _each.Count > 0 ? _each[_each.Count * 9 / 10] : 0;
            if (_each.Count > 0)
                Debug.Log("[draws] wave " + wave + ": half of the pictures up to " + _each[_each.Count / 2] + " draws, nine of ten up to " + often + ", the most " + _cost.x + "; up to " +
                          _cost.y / 1000 + "k triangles, " + _cost.z + " cast a shadow; dust and smoke fill the glass up to " + _cover.ToString("0.0") + " times over");
            if (often > MostDraws || _cost.x > 2 * MostDraws) _dear.Add("nine of ten pictures up to " + often + " draws, the most " + _cost.x + ", in wave " + wave);
            if (_cover > MostCover) _dear.Add("clouds " + _cover.ToString("0.0") + " times over the glass in wave " + wave);
            if (_run.Kills - kills != WaveRules.EnemyCount(wave)) _missing.Add("wave " + wave);
            if (_directs != null) yield break; // on film the weapon is chosen for its looks: one that fells a drone with each shot leaves no mark for a mere hit
            Assert.Greater(marks[(int)HitConfirmKind.Hit], 0, "no hit on a drone is marked in wave " + wave);
            Assert.Greater(marks[(int)HitConfirmKind.Elimination], 0, "no drone is marked as destroyed in wave " + wave);
            Assert.AreEqual(wave >= WaveRules.BreacherFromWave, marks[(int)HitConfirmKind.Blocked] > 0, "the mark for a shot that armour takes, in wave " + wave);
        }

        /// <summary>
        /// What the picture just drawn cost. The engine counts what its own editor's windows draw as well, in about every
        /// second picture: the cheapest of three in a row is the game's own.
        /// </summary>
        private void Weigh()
        {
#if UNITY_EDITOR
            _three[_turn++ % 3] = new Vector3Int(UnityEditor.UnityStats.drawCalls, UnityEditor.UnityStats.triangles, UnityEditor.UnityStats.shadowCasters);
            Vector3Int own = Vector3Int.Min(_three[0], Vector3Int.Min(_three[1], _three[2]));
            _cost = Vector3Int.Max(_cost, own);
            _each.Add(own.x);
#endif
            _cover = Mathf.Max(_cover, Covered());
        }

        /// <summary>How many times over the see-through pictures (dust, smoke, sparks) fill the glass: a phone's graphics chip pays for each layer.</summary>
        private float Covered()
        {
            var cam = _root.Rig.WorldCamera;
            float high = 2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad), all = 0f;
            foreach (var cloud in _clouds)
            {
                if (cloud == null || cloud.particleCount == 0) continue;
                float most = cloud.GetComponent<ParticleSystemRenderer>().maxParticleSize;
                int n = cloud.GetParticles(_puffs);
                for (int i = 0; i < n; i++)
                {
                    Vector3 at = cam.WorldToViewportPoint(_puffs[i].position);
                    if (at.z <= cam.nearClipPlane) continue;
                    float tall = Mathf.Min(_puffs[i].GetCurrentSize(cloud) / (at.z * high), most) * 0.5f, wide = tall / cam.aspect;
                    all += Mathf.Max(0f, Mathf.Min(1f, at.x + wide) - Mathf.Max(0f, at.x - wide)) * Mathf.Max(0f, Mathf.Min(1f, at.y + tall) - Mathf.Max(0f, at.y - tall));
                }
            }
            return all;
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

        private void Aim(Player who, float dt)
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
            Component at = best != null ? best : (Component)Breaking();
            bool other = _at != at;
            _at = at;
            _target = best;

            // The thumb goes to where the drone is and along with it, as far as the eye has got its way, and wanders beside it.
            float keeps = Mathf.Exp(-dt / 0.35f);
            _slip = _slip * keeps + new Vector2(Normal(), Normal()) * Mathf.Sqrt(1f - keeps * keeps);
            Vector2 swing = Vector2.zero;
            if (at != null)
            {
                Vector3 to = at.transform.position - Eye.position, now = Eye.eulerAngles;
                Vector3 angles = Quaternion.LookRotation(to).eulerAngles;
                if (other)
                {
                    _way = angles;
                    _goes = Vector2.zero;
                    _from = Time.time + who.Late;
                }
                Vector2 went = new Vector2(Mathf.DeltaAngle(_way.y, angles.y), Mathf.DeltaAngle(_way.x, angles.x)) / dt;
                _way = angles;
                _goes = Vector2.Lerp(_goes, Vector2.ClampMagnitude(went, who.Swipe), 1f - Mathf.Exp(-dt / who.Late));
                var off = new Vector2(Mathf.DeltaAngle(now.y, angles.y), Mathf.DeltaAngle(now.x, angles.x));
                if (Time.time >= _from) swing = Vector2.ClampMagnitude((off + _slip * who.Slips) * who.Firm + _goes, who.Swipe);

                // FIRE while the crosshair seems to be on it, and a little longer.
                if (_target != null && Vector3.Angle(Eye.forward, to) < AimHelp.Half(_target.Radius, to.magnitude) + 2f) _fireUntil = Time.time + 0.2f;
            }
            _swing = who.Eases > 0f ? Vector2.Lerp(_swing, swing, 1f - Mathf.Exp(-dt / who.Eases)) : swing;
            _root.Rig.Look.Turn(_swing * dt / 0.11f);
            Sight();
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
                else if (from.magnitude < (e.Kind == EnemyKind.Breacher ? 2f : 1.3f)) step += from.normalized + Flat(Eye.right).normalized * (_side * 0.5f);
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
