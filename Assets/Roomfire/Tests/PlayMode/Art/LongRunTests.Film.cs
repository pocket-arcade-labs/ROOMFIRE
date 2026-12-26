using System.Collections;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Roomfire.Core;
using Roomfire.Enemies;
using Roomfire.Recording;
using Roomfire.UI;
using Roomfire.UI.V2;
using UnityEngine;
using UnityEngine.TestTools;

namespace Roomfire.Tests.Art
{
    /// <summary>The scenes that the film of the game is cut from (docs/store/README.md, "The film").</summary>
    public sealed partial class LongRunTests
    {
        private const float FilmStep = 1f / 30f;

        /// <summary>Plays as somebody does who shows the game: lets a drone come out of the wall, then is sure of it, and never jerks.</summary>
        private static readonly Player Filmed = new Player { Name = "filmed", Late = 0.16f, Firm = 5f, Slips = 0.7f, Swipe = 230f, Notice = 0.7f, Moves = 0.6f, Eases = 0.1f };

        private FilmReel _reel;
        private WallBreach[] _holes;
        private System.Action _directs;
        private bool _sights;
        private float _sighted, _clock;

        /// <summary>
        /// Home, the card with the logo that ends every recap, each weapon turned to be looked at, one of them fired and
        /// reloaded in Cam Mode, and four waves with a weapon each: about a minute, played picture by picture. Asked for
        /// with "[film]" in a push (.github/workflows/film.yml); an hour of drawing without a graphics card.
        /// </summary>
        [UnityTest, Timeout(10800000), ByName]
        public IEnumerator AFilm()
        {
            if (!System.Environment.CommandLine.Contains(nameof(AFilm))) Assert.Ignore("an hour of drawing: only when asked for by its own name");
            Random.InitState(7);
            Photographed();
            Shape(1920, 1080);
            yield return Accept(false);
            AsOnAPhone();
            Time.captureDeltaTime = FilmStep;
            _clock = Time.unscaledTime;
            _reel = new GameObject("Reel").AddComponent<FilmReel>();
            _reel.Draw = Large;
            _reel.Between = HoldTheMarks;
            _reel.Begin(Path.Combine(Application.dataPath, "../film"), Width, Height);
            yield return Frames(30);
            _reel.Open("home");
            yield return Frames(75);
            _reel.Close();

            var card = RecapCards.Create(null, Width, Height);
            card.SetTime(RecapCards.Card.Outro, 0f, 3f);
            yield return Frames(15);
            _reel.Draw = () => (_large, card.Target); // it covers whatever was drawn before
            _reel.Open("card");
            for (int i = 0; i < 90; i++)
            {
                card.SetTime(RecapCards.Card.Outro, i * FilmStep, 3f);
                yield return null;
            }
            _reel.Close();
            _reel.Draw = Large;
            Object.Destroy(card.gameObject);

            var weapons = GameConfig.Instance.Weapons;
            var look = _root.Rig.Look;
            look.Lens = _root.Rig.WorldCamera.fieldOfView; // what aiming narrows
            yield return Press(Labelled("home.cam"), "CAM MODE");
            yield return InPlay();
            yield return Until(() => !_root.Rehearsal.Running, 60f, "the rehearsal does not end");
            yield return Until(() => !Shown(Named("toast")), 30f, "the first line stays");
            for (int w = 0; w < weapons.Length; w++) // in the same hands before the same wall: one follows the other on the beat
            {
                _root.Weapon.Equip(weapons[w]);
                for (int i = -30; i < 48; i++)
                {
                    Eye.rotation = Quaternion.Euler(9f - 0.4f * w - 0.02f * i, 28f - 1.6f * w - 0.1f * i, 0f);
                    if (i == 0) _root.Input.QueueInspect();
                    if (i == 4) _reel.Open("weapon" + (w + 1));
                    yield return null;
                }
                _reel.Close();
                yield return Frames(30);
            }
            _root.Weapon.Equip(weapons[WeaponCatalog.CorvinRifle - 1]);
            yield return Frames(45);
            _reel.Open("hands");
            for (int i = 0; i < 310; i++)
            {
                float t = i * FilmStep, way = Mathf.SmoothStep(0f, 1f, t / 3.4f);
                Eye.rotation = Quaternion.Euler(Mathf.Lerp(9f, 4f, way) + 0.3f * Mathf.Sin(2.1f * t), Mathf.Lerp(27f, 14f, way) + 0.4f * Mathf.Sin(1.3f * t), 0f);
                switch (i)
                {
                    case 6: _root.Input.QueueInspect(); break;
                    case 96: Hold(true); break;
                    case 122: Hold(false); break;
                    case 150: case 218: _root.Input.ToggleAim(); break;
                    case 166: case 188: Hold(true); break;
                    case 176: case 198: Hold(false); break;
                    case 232: _root.Input.QueueReload(); break;
                }
                yield return null;
            }
            _reel.Close();
            yield return LeaveByMenu();
            yield return At(RfMenu.Home);

            yield return Begin();
            Time.captureDeltaTime = FilmStep;
            _holes = _root.Pve.GetComponentsInChildren<WallBreach>(true);
            _root.Weapon.Equip(weapons[WeaponCatalog.HaldenSmg - 1]);
            _directs = Roll("wall", 9f, () => Breaking() != null);
            yield return Wave(Filmed, "");

            _root.Weapon.Equip(weapons[WeaponCatalog.TallowMarksman - 1]);
            _sights = true;
            _directs = Roll("sights", 8f, () => Alive() >= 2);
            Next(5);
            yield return Wave(Filmed, "");
            _sights = false;
            if (_root.Input.Aiming) _root.Input.ToggleAim();

            _root.Weapon.Equip(weapons[WeaponCatalog.BastionShotgun - 1]);
            _directs = Roll("breacher", 11f, () => System.Array.Exists(_holes, h => h.IsOpening && h.Size == BreachSize.Breacher));
            Next(4);
            yield return Wave(Filmed, "");

            _root.Weapon.Equip(weapons[WeaponCatalog.MorrowLmg - 1]);
            _directs = Roll("crowd", 10f, () => Alive() >= 4);
            Next(7);
            yield return Wave(Filmed, "");

            _directs = null;
            _holes = null;
            _reel.End();
            Time.captureDeltaTime = 0f;
            Press(false);
            yield return LeaveByMenu();
            NoFaults();
        }

        protected override void Ending()
        {
            if (_reel != null) Object.Destroy(_reel.gameObject);
            _reel = null;
        }

        private static IEnumerator Frames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        /// <summary>Films so many seconds, once, from the moment that <paramref name="from"/> is so.</summary>
        private System.Action Roll(string scene, float seconds, System.Func<bool> from)
        {
            int left = Mathf.RoundToInt(seconds / FilmStep);
            bool on = false;
            return () =>
            {
                if (left == 0 || !on && !from()) return;
                if (!on) _reel.Open(scene);
                on = true;
                if (--left == 0) _reel.Close();
            };
        }

        private int Alive()
        {
            int n = 0;
            foreach (var e in _drones) if (e.IsAlive) n++;
            return n;
        }

        /// <summary>A wall that gives way, with nothing out of it yet, nearest to where the player looks: whoever is filmed turns there first.</summary>
        private WallBreach Breaking()
        {
            WallBreach nearest = null;
            if (_holes == null) return null;
            float least = float.MaxValue;
            foreach (var h in _holes)
            {
                if (!h.IsOpening) continue;
                float turn = Vector3.Angle(Eye.forward, h.transform.position - Eye.position);
                if (turn >= least) continue;
                least = turn;
                nearest = h;
            }
            return nearest;
        }

        /// <summary>Over the sights at what is not too near, and never for less than a moment.</summary>
        private void Sight()
        {
            if (!_sights || Time.time < _sighted + 0.8f) return;
            bool aims = _target != null && !Gun.IsReloading && (_target.transform.position - Eye.position).magnitude > 1.4f;
            if (aims == _root.Input.Aiming) return;
            _root.Input.ToggleAim();
            _sighted = Time.time;
        }

        private (RenderTexture, RenderTexture) Large()
        {
            var eye = _root.Rig.WorldCamera;
            eye.targetTexture = _large;
            eye.Render();
            eye.targetTexture = _small;
            return (_large, _ui);
        }

        /// <summary>
        /// The marks of a hit count real seconds, as they run on while the game is paused, and a picture of the film takes
        /// longer to draw than a mark stands. Each frame moves their beginning on by what it took too long, so they stand as
        /// long as on a phone.
        /// </summary>
        private void HoldTheMarks()
        {
            const BindingFlags kept = BindingFlags.Instance | BindingFlags.NonPublic;
            float now = Time.unscaledTime, over = now - _clock - FilmStep;
            _clock = now;
            var hud = _root.Pve != null ? typeof(PveDirector).GetField("_hud", kept).GetValue(_root.Pve) : null;
            if (hud == null) return;
            void Later(object of, string since)
            {
                var field = of.GetType().GetField(since, kept);
                if (field.GetValue(of) is float[] all)
                    for (int i = 0; i < all.Length; i++) all[i] += over;
                else field.SetValue(of, (float)field.GetValue(of) + over);
            }
            Later(typeof(PveHud).GetField("_hitmarker", kept).GetValue(hud), "_shownAt");
            var hurt = typeof(PveHud).GetField("_damage", kept).GetValue(hud);
            Later(hurt, "_at");
            Later(hurt, "_flashAt");
        }
    }
}
