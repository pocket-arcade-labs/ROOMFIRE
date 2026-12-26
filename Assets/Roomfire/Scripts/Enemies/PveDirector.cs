using System.Collections.Generic;
using Roomfire.CameraRig;
using Roomfire.Core;
using Roomfire.Effects;
using Roomfire.Multiplayer;
using Roomfire.Recording;
using Roomfire.UI;
using Roomfire.Weapons;
using UnityEngine;

namespace Roomfire.Enemies
{
    /// <summary>
    /// Runs "Defend the Room" (spec §4): room scan → waves through the walls → run over → recap.
    /// Rules (waves, pacing, score, health) live in the tested PveRun; this class places the breaches,
    /// owns the pools and wires weapon, HUD, haptics and recording.
    /// </summary>
    public sealed class PveDirector : MonoBehaviour
    {
        public const string BestWaveKey = "rf.pve.bestWave";
        private const int BreachPoolSize = 8;
        /// <summary>How often a drone comes through a hole that is there already.</summary>
        private const float ReuseShare = 0.35f;
        private const int PlaceTries = 12;
        /// <summary>The marks tell the drones of one kind from those of the next by this step.</summary>
        private const int KeysPerPool = 64;
        /// <summary>How far ahead a hole in the floor may be (m).</summary>
        private const float FloorBreachNear = 1.7f, FloorBreachFar = 3f;

        private ArRig _rig;
        private WeaponRig _weapon;
        private PveHud _hud;
        private RoomScanner _scanner;
        private PostMatchFlow _postMatch;
        private PveContext _ctx;
        private PveRun _run;
        private EnemyDefinition[] _defs;
        private readonly List<Enemy>[] _pools = new List<Enemy>[3];
        private readonly WallBreach[] _breaches = new WallBreach[BreachPoolSize];
        private System.Action<WallBreach> _onBreach;
        private Transform _poolRoot;
        private bool _active, _recording, _over;
        private int _shots, _shotHits, _lastWall = -1;

        public bool IsActive => _active;
        /// <summary>A run is going on: past the room scan, and not over yet.</summary>
        public bool IsPlaying => _active && !_over && _run.Phase != PvePhase.Idle;
        public event System.Action ExitRequested;
        /// <summary>The player is down and the results are about to show.</summary>
        public event System.Action RunOver;
        /// <summary>The room scan began (true) or is over: the weapon and its buttons come with the run.</summary>
        public event System.Action<bool> ScanChanged;

        public void Init(GameConfig config, ArRig rig, WeaponRig weapon, PveHud hud, RoomScanner scanner, PostMatchFlow postMatch, ImpactFx fx)
        {
            _rig = rig;
            _weapon = weapon;
            _hud = hud;
            _scanner = scanner;
            _postMatch = postMatch;
            _defs = config.Enemies;

            _poolRoot = new GameObject("PvE").transform;
            _poolRoot.SetParent(transform, false);
            _ctx = new PveContext { PlayerCamera = rig.WorldCamera.transform, Fx = fx, Debris = fx.Debris, Walls = scanner.Walls };
            _ctx.Projectiles = ProjectilePool.Create(_poolRoot, _ctx);
            _ctx.OnKilled = OnEnemyKilled;
            _ctx.OnPlayerDamaged = OnPlayerDamaged;
            _ctx.OnHit = hud.ShowHit;

            for (int k = 0; k < 3; k++)
            {
                var def = DefinitionFor((EnemyKind)k);
                _pools[k] = new List<Enemy>(def.PoolSize);
                for (int i = 0; i < def.PoolSize; i++) _pools[k].Add(Enemy.Create(def, _ctx, _poolRoot));
            }
            for (int i = 0; i < BreachPoolSize; i++) _breaches[i] = WallBreach.Create(_poolRoot, fx);
            _onBreach = OnBreach;

            _run = new PveRun(System.Environment.TickCount);
            _run.WaveStarted += w => _hud.ShowBanner(w < 100 ? "WAVE " + w : "WAVE");
            _run.WaveCleared += OnWaveCleared;
            _run.GameOver += OnGameOver;

            _hud.StartNowRequested += () => { if (_scanner.IsScanning) _scanner.EndScan(); };
            _hud.PlayAgainRequested += Restart;
            _hud.MenuRequested += () => ExitRequested?.Invoke();
            _hud.RecapRequested += () => _postMatch.OpenRecap();
            _poolRoot.gameObject.SetActive(false);
        }

        internal EnemyDefinition DefinitionFor(EnemyKind kind)
        {
            if (_defs != null)
                foreach (var d in _defs)
                    if (d != null && d.Kind == kind) return d;
            return EnemyDefinition.CreateDefault(kind);
        }

        /// <summary>Starts a session: scan first, then the run begins by itself.</summary>
        public void Enter()
        {
            enabled = true; // back on after a fault switched it off; a repeat fault exits again
            _active = true;
            _over = false;
            _run.Reset();
            _poolRoot.gameObject.SetActive(true);
            _weapon.Controller.Fired -= CountShot;
            _weapon.Controller.Fired += CountShot;
            _hud.ShowScan();
            SetScanning(true);
            _scanner.BeginScan();
        }

        private void SetScanning(bool on)
        {
            _weapon.Motion.Stowed = on;
            ScanChanged?.Invoke(on);
        }

        public void Exit()
        {
            if (_recording) { _postMatch.Cancel(); _recording = false; }
            _active = false;
            ClearField();
            _ctx.Fx.Clear();
            _scanner.Stop();
            SetScanning(false);
            _hud.Hide();
            _weapon.Controller.Fired -= CountShot;
            _poolRoot.gameObject.SetActive(false);
        }

        /// <summary>The phone's back button on the results of a run: as MENU there. False during a run.</summary>
        public bool Back()
        {
            if (!_active || !_over) return false;
            ExitRequested?.Invoke();
            return true;
        }

        private void Restart()
        {
            ClearField();
            _ctx.Fx.Clear();
            _over = false;
            _scanner.StandInTheMiddle();
            _hud.ShowPlaying();
            BeginRun();
        }

        private void BeginRun()
        {
            SetScanning(false);
            _shots = _shotHits = 0;
            _lastWall = -1;
            _weapon.Controller.Refill();
            _ctx.FloorY = _scanner.FloorY;
            _run.Start();
            _hud.ShowPlaying();
            _postMatch.Begin(RecordingSettings.MatchOptions);
            _recording = true;
        }

        private void ClearField()
        {
            foreach (var b in _breaches) b.ForceClose();
            foreach (var pool in _pools)
                foreach (var e in pool)
                    if (e.gameObject.activeSelf) e.Despawn();
            _ctx.Active.Clear();
            _ctx.Projectiles.Clear();
        }

        // An exception here would repeat every frame: it switches this off once and is listed on the boot overlay.
        private void Update()
        {
            try { UpdateFrame(); }
            catch (System.Exception e)
            {
                BootDiagnostics.FrameFault(this, "PveDirector.Update", e);
                Faulted?.Invoke();
            }
        }

        /// <summary>
        /// Raised after a per-frame exception switched this mode off: the root takes the player
        /// back to the menu with a notice, so a broken run never just freezes (DECISIONS 84).
        /// </summary>
        public event System.Action Faulted;

        private void UpdateFrame()
        {
            if (!_active) return;

            if (_run.Phase == PvePhase.Idle)
            {
                _hud.SetScan(_scanner.ScanStep, _rig.KnowsRoom, _scanner.HasFloor, _scanner.Walls.Count, _scanner.ScanProgress);
                if (_scanner.IsReady) BeginRun();
                return;
            }

            _ctx.FloorY = _scanner.FloorY;
            if (_run.Tick(Time.deltaTime, out EnemyKind kind)) OpenBreach(kind);

            // Prune finished enemies from the active list (despawned after their death effect).
            for (int i = _ctx.Active.Count - 1; i >= 0; i--)
                if (!_ctx.Active[i].gameObject.activeSelf) _ctx.Active.RemoveAt(i);

            _hud.SetStatus(_run.Health.Current, _run.Wave, _run.RemainingInWave, _run.Score, _run.Phase == PvePhase.Break ? _run.BreakRemaining : 0f);
            MarkTheWay();
        }

        /// <summary>
        /// A phone shows a small part of the room, and most drones come over the floor: whatever is out of the picture
        /// is marked on the side to turn to, from the moment its wall gives way.
        /// </summary>
        private void MarkTheWay()
        {
            var ways = _hud.Ways;
            ways.Begin(_rig.WorldCamera);
            for (int k = 0; k < _pools.Length; k++)
                for (int i = 0; i < _pools[k].Count; i++)
                    if (_pools[k][i].IsAlive) PointAt(ways, k * KeysPerPool + i, _pools[k][i].transform.position);
            for (int i = 0; i < _breaches.Length; i++)
                if (_breaches[i].IsOpening) PointAt(ways, _pools.Length * KeysPerPool + i, _breaches[i].transform.position);
            ways.End(Time.deltaTime);
        }

        /// <summary>The drone the crosshair is on, or beside by less than <see cref="AimHelp.Rim"/>. Null if there is none, or a wall is before it.</summary>
        public Enemy AimedAt()
        {
            Transform eye = _rig.WorldCamera.transform;
            Enemy found = null;
            float least = AimHelp.Rim;
            foreach (var e in _ctx.Active)
            {
                if (!e.IsAlive) continue;
                Vector3 way = e.transform.position - eye.position;
                float beside = Vector3.Angle(eye.forward, way) - AimHelp.Half(e.Radius, way.magnitude);
                if (beside >= least) continue;
                least = beside;
                found = e;
            }
            return found != null && !Hidden(eye.position, found.transform.position) ? found : null;
        }

        private void PointAt(WayMarks ways, int key, Vector3 at) => ways.Point(key, at, WayMark.Nearness(Flat(at - _ctx.PlayerFeet).magnitude));

        /// <summary>
        /// A drone of this kind is on its way: the wall cracks, or it uses a hole that is there. One that the player cannot
        /// see from where they are now, as after they went into another room, is used only when there is no other way.
        /// </summary>
        private void OpenBreach(EnemyKind kind)
        {
            WallBreach free = null, idle = null;
            bool seen = false;
            foreach (var b in _breaches)
            {
                if (b.IsIdle) idle = b;
                else if (!seen && b.IsFree && (b.Size == (BreachSize)kind || b.Size == BreachSize.Floor))
                {
                    free = b;
                    seen = !Hidden(_rig.WorldCamera.transform.position, b.transform.position);
                }
            }
            if (free != null && (idle == null || seen && Random.value < ReuseShare)) free.Again(WaveRules.PortalTelegraphSeconds, (int)kind, _onBreach);
            else if (idle == null) _run.EnemyDespawned();
            else
            {
                BreachSize size = Place(DefinitionFor(kind), out Vector3 centre, out Quaternion intoRoom);
                idle.Open(size, centre, intoRoom, _scanner.FloorY, WaveRules.PortalTelegraphSeconds, (int)kind, _onBreach);
            }
        }

        private void OnBreach(WallBreach breach)
        {
            var kind = (EnemyKind)breach.Payload;
            Enemy enemy = null;
            foreach (var e in _pools[(int)kind]) if (!e.gameObject.activeSelf) { enemy = e; break; }
            if (enemy == null || _over) { _run.EnemyDespawned(); return; }
            enemy.Spawn(breach.transform.position, breach.transform.rotation, WaveRules.HealthScale(_run.Wave), WaveRules.DamageScale(_run.Wave));
            _ctx.Active.Add(enemy);
        }

        /// <summary>
        /// Where the next hole goes: in a scanned wall, not the one just used, preferring walls in front of the
        /// player so that they see it, and clear of the holes that are there. The first one of a run is where the
        /// player looks. A phone that was in more than one room knows the walls of all of them: a hole opens only where
        /// nothing that was found stands before it. With no room for it on a wall, or no wall found, it is in the floor
        /// (spec §4 fallback).
        /// </summary>
        internal BreachSize Place(EnemyDefinition def, out Vector3 centre, out Quaternion intoRoom)
        {
            var cam = _rig.WorldCamera.transform;
            float floor = _scanner.FloorY;
            var size = (BreachSize)def.Kind;
            Rect frame = WallBreach.Frame(size);
            var walls = _scanner.Walls;
            Vector3 look = Flat(cam.forward).normalized;
            bool first = _lastWall < 0;
            long hidden = 0; // a bit for each wall
            for (int tries = 0; tries < PlaceTries && walls.Count > 0; tries++)
            {
                int best = -1;
                float bestScore = float.MinValue;
                for (int i = 0; i < walls.Count; i++)
                {
                    if (walls[i].StaysWhole || (hidden & 1L << i) != 0) continue;
                    Vector3 to = Flat(walls[i].Center - cam.position);
                    float score = Vector3.Dot(look, to.normalized) + (first ? 0f : Random.value * 1.2f) - (i == _lastWall ? 1.5f : 0f);
                    // The side of a cupboard is a wall too. A hole up on the wall can come down to fit it; one that stands
                    // on the floor and is taller would gape in the air above it, so there any wall as tall comes first.
                    if (walls[i].Center.y + walls[i].HalfHeight > floor + def.BreachBottom + frame.height * 0.75f) score += def.BreachBottom > 0f ? 0.8f : 5f;
                    if (score > bestScore) { bestScore = score; best = i; }
                }
                if (best < 0) break;
                var wall = walls[best];
                float reach = Mathf.Max(0f, wall.HalfWidth - frame.width * 0.5f);
                float x = first ? Mathf.Clamp(SeenAt(wall, cam.position, look), -reach, reach) : Random.Range(-1f, 1f) * reach;
                float y = floor + def.BreachBottom - frame.yMin;
                if (def.BreachBottom > 0f) y = Mathf.Min(y, Mathf.Max(wall.Center.y + wall.HalfHeight - frame.yMax, floor - frame.yMin));
                centre = wall.Center + wall.Right * x + wall.Normal * 0.005f;
                centre.y = y;
                if (Hidden(cam.position, centre))
                {
                    hidden |= 1L << best;
                    tries--;
                    continue;
                }
                if (Crowded(centre, frame))
                {
                    first = false;
                    continue;
                }
                _lastWall = best;
                intoRoom = Quaternion.LookRotation(Flat(wall.Normal), Vector3.up);
                return size;
            }

            // Somewhere on the scanned floor, a few steps ahead; what was not scanned may lie behind the real wall.
            Vector3 ahead = Flat(cam.forward);
            ahead = ahead.sqrMagnitude < 1e-4f ? Vector3.forward : ahead.normalized;
            frame = WallBreach.Frame(BreachSize.Floor);
            Vector3 way = ahead;
            centre = cam.position + ahead * FloorBreachNear;
            for (int tries = 0; tries < PlaceTries; tries++)
            {
                way = Quaternion.Euler(0f, Random.Range(-65f, 65f), 0f) * ahead;
                centre = cam.position + way * Random.Range(FloorBreachNear, FloorBreachFar);
                bool scanned = Physics.Raycast(centre, Vector3.down, out RaycastHit hit, 3f, 1 << Layers.Room, QueryTriggerInteraction.Ignore) &&
                               hit.normal.y > 0.9f && Mathf.Abs(hit.point.y - floor) < 0.1f;
                centre.y = floor + 0.005f;
                if (scanned && !Crowded(centre, frame)) break;
            }
            centre.y = floor + 0.005f;
            intoRoom = Quaternion.LookRotation(Vector3.up, way);
            return BreachSize.Floor;
        }

        /// <summary>How far to the right of a wall's middle somebody looks at it (m), who stands <paramref name="at"/>; 0 if they look past it.</summary>
        private static float SeenAt(in RoomWall wall, Vector3 at, Vector3 look)
        {
            float to = Vector3.Dot(wall.Center - at, wall.Normal), along = Vector3.Dot(look, wall.Normal);
            return along > -0.1f || to > 0f ? 0f : Vector3.Dot(at + look * (to / along) - wall.Center, wall.Right);
        }

        /// <summary>A surface that was found stands between the eye and that place.</summary>
        private static bool Hidden(Vector3 eye, Vector3 place)
        {
            Vector3 way = place - eye;
            float far = way.magnitude - 0.1f;
            return far > 0f && Physics.Raycast(eye, way, far, 1 << Layers.Room, QueryTriggerInteraction.Ignore);
        }

        private bool Crowded(Vector3 centre, Rect frame)
        {
            foreach (var b in _breaches) if (b.Touches(centre, frame)) return true;
            return false;
        }

        private void OnWaveCleared(int wave)
        {
            _hud.ShowBanner("CLEAR");
            Haptics.Pulse(0.5f, 0.3f);
            if (!WaveRules.Introduces(wave + 1, PlayerPrefs.GetInt(BestWaveKey, 0), out EnemyKind kind)) return;
            // Before a page's camera the phone only turns: nobody gets behind a drone there, and a turn takes the phone aside.
            _hud.Introduce(DefinitionFor(kind).DisplayName,
                kind == EnemyKind.Breacher ? _rig.OnPage ? "Its front is armoured. Keep firing." : "Its front is armoured. Get behind it."
                : _rig.OnPage ? "Its shots are slow. Turn out of the way." : "Its shots are slow. Step aside.");
        }

        private void OnEnemyKilled(Enemy e)
        {
            _run.EnemyKilled(e.Kind);
            Haptics.Pulse(e.Kind == EnemyKind.Breacher ? 0.9f : 0.55f, 0.6f);
            if (_recording) _postMatch.Mark(MomentKind.Kill);
        }

        private void OnPlayerDamaged(float amount, Vector3 from)
        {
            if (_run.Phase == PvePhase.GameOver) return;
            _hud.ShowDamage(from, amount, _rig.WorldCamera.transform); // first: the run may end with this hit, and its results clear the screen
            _run.DamagePlayer(amount);
            _ctx.Fx.Sounds.Here(_run.Phase == PvePhase.GameOver ? "death" : "hurt");
            Haptics.Pulse(DamageFeedback.HapticIntensity(amount), DamageFeedback.HapticSharpness);
        }

        private void CountShot(ShotEvent e)
        {
            _shots++;
            if (e.Hit && e.HitCollider != null && e.HitCollider.gameObject.layer == Layers.Enemy) _shotHits++;
        }

        private void OnGameOver()
        {
            _over = true;
            RunOver?.Invoke();
            // Drones power down with the player and fall where they stand, so nothing keeps attacking the end screen.
            foreach (var e in _ctx.Active) if (e.IsAlive) e.Collapse();
            ClearField();
            int best = PlayerPrefs.GetInt(BestWaveKey, 0);
            bool newBest = _run.Kills > 0 && _run.Wave > best; // whoever fell to the first drone has not set one
            if (newBest) { best = _run.Wave; PlayerPrefs.SetInt(BestWaveKey, best); PlayerPrefs.Save(); }
            Haptics.Pulse(1f, 0.1f);

            bool recap = false;
            if (_recording)
            {
                _recording = false;
                int wave = _run.Wave, kills = _run.Kills, score = _run.Score;
                float acc = _shots > 0 ? Mathf.Clamp01((float)_shotHits / _shots) : 0f;
                recap = _postMatch.Finish(() => new RecapData
                {
                    PlayerName = PlayerPrefs.GetString(MpFlow.NamePref, NetSession.NoName),
                    ModeName = "DEFEND THE ROOM",
                    Outcome = MatchOutcome.Defeat,
                    ResultText = "WAVE " + wave,
                    Kills = kills,
                    Deaths = 1,
                    Accuracy = acc,
                    IsMvp = newBest,
                    BadgeText = "NEW BEST",
                    Score = score,
                }, true);
            }
            bool levelUp = PlayerLevel.Earn(Progression.RunXp(_run.Score, _run.Kills), out string earned, out float level);
            _hud.ShowOver(_run.Wave, best, _run.Kills, _run.Score, newBest, recap, earned, level, levelUp);
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
    }
}
