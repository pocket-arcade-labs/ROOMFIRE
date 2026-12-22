using System.Collections.Generic;
using Roomfire.CameraRig;
using Roomfire.Core;
using Roomfire.Recording;
using Roomfire.UI;
using Roomfire.Weapons;
using UnityEngine;

namespace Roomfire.Enemies
{
    /// <summary>
    /// Runs "Defend the Room" (spec §4): room scan → waves from wall portals → run over → recap.
    /// Rules (waves, pacing, score, health) live in the tested PveRun; this class places portals,
    /// owns the pools and wires weapon, HUD, haptics and recording.
    /// </summary>
    public sealed class PveDirector : MonoBehaviour
    {
        public const string BestWaveKey = "rf.pve.bestWave";
        private const int PortalPoolSize = 8;
        private const float FallbackPortalDistance = 3f;

        private ArRig _rig;
        private WeaponRig _weapon;
        private PveHud _hud;
        private RoomScanner _scanner;
        private PostMatchFlow _postMatch;
        private PveContext _ctx;
        private PveRun _run;
        private EnemyDefinition[] _defs;
        private readonly List<Enemy>[] _pools = new List<Enemy>[3];
        private readonly WallPortal[] _portals = new WallPortal[PortalPoolSize];
        private System.Action<WallPortal> _onPortalOpen;
        private Transform _poolRoot;
        private bool _active, _recording, _over;
        private int _shots, _shotHits, _lastWall = -1;

        public bool IsActive => _active;
        public event System.Action ExitRequested;

        public void Init(GameConfig config, ArRig rig, WeaponRig weapon, PveHud hud, RoomScanner scanner, PostMatchFlow postMatch)
        {
            _rig = rig;
            _weapon = weapon;
            _hud = hud;
            _scanner = scanner;
            _postMatch = postMatch;
            _defs = config.Enemies;

            _poolRoot = new GameObject("PvE").transform;
            _poolRoot.SetParent(transform, false);
            _ctx = new PveContext { PlayerCamera = rig.WorldCamera.transform };
            _ctx.Fx = EnemyFx.Create(_poolRoot);
            _ctx.Projectiles = ProjectilePool.Create(_poolRoot, _ctx);
            _ctx.Debris = DebrisField.Create(_poolRoot);
            _ctx.Debris.Smoked += _ctx.Fx.Smoke;
            _ctx.OnKilled = OnEnemyKilled;
            _ctx.OnPlayerDamaged = OnPlayerDamaged;
            _ctx.OnHit = OnEnemyHit;

            for (int k = 0; k < 3; k++)
            {
                var def = DefinitionFor((EnemyKind)k);
                _pools[k] = new List<Enemy>(def.PoolSize);
                for (int i = 0; i < def.PoolSize; i++) _pools[k].Add(Enemy.Create(def, _ctx, _poolRoot));
            }
            for (int i = 0; i < PortalPoolSize; i++) _portals[i] = WallPortal.Create(_poolRoot);
            _onPortalOpen = OnPortalOpen;

            _run = new PveRun(System.Environment.TickCount);
            _run.WaveStarted += w => _hud.ShowBanner(w < 100 ? "WAVE " + w : "WAVE");
            _run.WaveCleared += _ => { _hud.ShowBanner("CLEAR"); Haptics.Pulse(0.5f, 0.3f); };
            _run.GameOver += OnGameOver;

            _hud.StartNowRequested += () => { if (_scanner.IsScanning) _scanner.EndScan(); };
            _hud.PlayAgainRequested += Restart;
            _hud.MenuRequested += () => ExitRequested?.Invoke();
            _hud.RecapRequested += () => _postMatch.OpenRecap();
            _poolRoot.gameObject.SetActive(false);
        }

        private EnemyDefinition DefinitionFor(EnemyKind kind)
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
            _scanner.BeginScan();
        }

        public void Exit()
        {
            if (_recording) { _postMatch.Cancel(); _recording = false; }
            _active = false;
            ClearField();
            _ctx.Debris.Clear();
            _scanner.Stop();
            _hud.Hide();
            _weapon.Controller.Fired -= CountShot;
            _poolRoot.gameObject.SetActive(false);
        }

        private void Restart()
        {
            ClearField();
            _ctx.Debris.Clear();
            _over = false;
            _hud.ShowPlaying();
            BeginRun();
        }

        private void BeginRun()
        {
            _shots = _shotHits = 0;
            _ctx.FloorY = _scanner.FloorY;
            _run.Start();
            _hud.ShowPlaying();
            _postMatch.Begin(RecordingSettings.MatchOptions);
            _recording = true;
        }

        private void ClearField()
        {
            foreach (var p in _portals) p.ForceClose();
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
                _hud.SetScan(_scanner.HasFloor, _scanner.Walls.Count, _scanner.ScanProgress);
                if (_scanner.IsReady) BeginRun();
                return;
            }

            _ctx.FloorY = _scanner.FloorY;
            if (_run.Tick(Time.deltaTime, out EnemyKind kind)) OpenPortal(kind);

            // Prune finished enemies from the active list (despawned after their death effect).
            for (int i = _ctx.Active.Count - 1; i >= 0; i--)
                if (!_ctx.Active[i].gameObject.activeSelf) _ctx.Active.RemoveAt(i);

            _hud.SetStatus(_run.Health.Current, _run.Wave, _run.RemainingInWave, _run.Score, _run.Phase == PvePhase.Break ? _run.BreakRemaining : 0f);
        }

        private void OpenPortal(EnemyKind kind)
        {
            var def = DefinitionFor(kind);
            WallPortal portal = null;
            foreach (var p in _portals) if (p.IsIdle) { portal = p; break; }
            if (portal == null) { _run.EnemyDespawned(); return; }

            PortalPose(def, out Vector3 center, out Quaternion rot);
            portal.Open(center, rot, def.PortalSize, WaveRules.PortalTelegraphSeconds, (int)kind, _onPortalOpen);
        }

        private void OnPortalOpen(WallPortal portal)
        {
            var kind = (EnemyKind)portal.Payload;
            Enemy enemy = null;
            foreach (var e in _pools[(int)kind]) if (!e.gameObject.activeSelf) { enemy = e; break; }
            if (enemy == null || _over) { _run.EnemyDespawned(); return; }
            enemy.Spawn(portal.transform.position, portal.transform.rotation, WaveRules.HealthScale(_run.Wave));
            _ctx.Active.Add(enemy);
        }

        /// <summary>
        /// Portal on a detected wall, not the one just used, preferring walls in front of the player
        /// so the opening is seen; floating 3 m out when the room has no walls (spec §4 fallback).
        /// </summary>
        private void PortalPose(EnemyDefinition def, out Vector3 center, out Quaternion rot)
        {
            var cam = _rig.WorldCamera.transform;
            float floor = _scanner.FloorY;
            float halfH = def.PortalSize * 0.5f;
            var walls = _scanner.Walls;
            if (walls.Count > 0)
            {
                int best = -1;
                float bestScore = float.MinValue;
                for (int i = 0; i < walls.Count; i++)
                {
                    var w = walls[i];
                    Vector3 to = w.Center - cam.position; to.y = 0f;
                    float facing = Vector3.Dot(Flat(cam.forward).normalized, to.normalized);
                    float score = facing + Random.value * 1.2f - (i == _lastWall ? 1.5f : 0f);
                    if (score > bestScore) { bestScore = score; best = i; }
                }
                _lastWall = best;
                var wall = walls[best];
                float x = Random.Range(-1f, 1f) * Mathf.Max(0f, wall.HalfWidth - 0.45f);
                float wallBottom = wall.Center.y - wall.HalfHeight, wallTop = wall.Center.y + wall.HalfHeight;
                float y = Mathf.Max(floor + def.PortalBottom + halfH, wallBottom + halfH);
                y = Mathf.Min(y, Mathf.Max(wallTop - halfH, floor + halfH));
                center = wall.Center + wall.Right * x;
                center.y = y;
                center += wall.Normal * 0.01f;
                rot = Quaternion.LookRotation(wall.Normal, Vector3.up);
                return;
            }

            Vector3 fwd = Flat(cam.forward);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd = Quaternion.Euler(0f, Random.Range(-70f, 70f), 0f) * fwd.normalized;
            center = cam.position + fwd * FallbackPortalDistance;
            center.y = floor + def.PortalBottom + halfH;
            rot = Quaternion.LookRotation(-fwd, Vector3.up);
        }

        private void OnEnemyHit(Enemy e, float damage, bool lethal) { }

        private void OnEnemyKilled(Enemy e)
        {
            _run.EnemyKilled(e.Kind);
            Haptics.Pulse(e.Kind == EnemyKind.Breacher ? 0.9f : 0.55f, 0.6f);
            if (_recording) _postMatch.Mark(MomentKind.Kill);
        }

        private void OnPlayerDamaged(float amount, Vector3 from)
        {
            if (_run.Phase == PvePhase.GameOver) return;
            _run.DamagePlayer(amount);
            _hud.ShowDamage(from, amount, _rig.WorldCamera.transform);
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
            // Drones power down with the player and fall where they stand, so nothing keeps attacking the end screen.
            foreach (var e in _ctx.Active) if (e.IsAlive) e.Collapse();
            ClearField();
            int best = PlayerPrefs.GetInt(BestWaveKey, 0);
            bool newBest = _run.Wave > best;
            if (newBest) { best = _run.Wave; PlayerPrefs.SetInt(BestWaveKey, best); PlayerPrefs.Save(); }
            Haptics.Pulse(1f, 0.1f);

            bool recap = false;
            if (_recording)
            {
                _recording = false;
                int wave = _run.Wave, kills = _run.Kills;
                float acc = _shots > 0 ? Mathf.Clamp01((float)_shotHits / _shots) : 0f;
                recap = _postMatch.Finish(() => new RecapData
                {
                    PlayerName = "PLAYER",
                    ModeName = "DEFEND THE ROOM",
                    Outcome = MatchOutcome.Defeat,
                    ResultText = "WAVE " + wave,
                    Kills = kills,
                    Deaths = 1,
                    Accuracy = acc,
                    IsMvp = newBest,
                }, true);
            }
            _hud.ShowOver(_run.Wave, best, _run.Kills, _run.Score, newBest, recap);
        }

        private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
    }
}
