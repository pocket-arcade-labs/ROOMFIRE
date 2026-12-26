using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class PveTests
    {
        [Test]
        public void Breacher_FrontArmorHalvesDamage_BackIsWeakPoint_SideUnchanged()
        {
            var b = EnemyStats.For(EnemyKind.Breacher);
            Assert.That(EnemyDamage.Apply(b, 40f, 1f), Is.EqualTo(20f).Within(1e-4));
            Assert.That(EnemyDamage.Apply(b, 40f, -1f), Is.EqualTo(60f).Within(1e-4));
            Assert.That(EnemyDamage.Apply(b, 40f, 0f), Is.EqualTo(40f).Within(1e-4));
        }

        [Test]
        public void TheMark_IsHollowOnFrontArmour_AndSaysWhenADroneIsDestroyed()
        {
            var b = EnemyStats.For(EnemyKind.Breacher);
            Assert.That(EnemyDamage.Mark(b, 1f, false), Is.EqualTo(HitConfirmKind.Blocked));
            Assert.That(EnemyDamage.Mark(b, 0f, false), Is.EqualTo(HitConfirmKind.Hit));
            Assert.That(EnemyDamage.Mark(b, -1f, false), Is.EqualTo(HitConfirmKind.Hit));
            Assert.That(EnemyDamage.Mark(b, 1f, true), Is.EqualTo(HitConfirmKind.Elimination));
            Assert.That(EnemyDamage.Mark(EnemyStats.For(EnemyKind.Warden), 1f, false), Is.EqualTo(HitConfirmKind.Hit));
            // Hollow means that less gets through, and only then.
            for (float facing = -1f; facing <= 1f; facing += 0.05f)
                Assert.That(EnemyDamage.Mark(b, facing, false) == HitConfirmKind.Blocked, Is.EqualTo(EnemyDamage.Apply(b, 40f, facing) < 40f), "facing " + facing);
        }

        [Test]
        public void UnarmoredEnemies_TakeFullDamageFromAnyAngle()
        {
            var s = EnemyStats.For(EnemyKind.Skitter);
            Assert.That(EnemyDamage.Apply(s, 25f, 1f), Is.EqualTo(25f));
            Assert.That(EnemyDamage.Apply(s, 25f, -1f), Is.EqualTo(25f));
        }

        /// <summary>Damage a second with every shot on a drone, reloads counted; nobody taps more than five times a second.</summary>
        private static float Lasting(int weapon)
        {
            var w = WeaponCatalog.Get(weapon);
            float shot = w.FireMode == FireMode.Semi ? System.Math.Max(0.2f, w.SecondsBetweenShots) : w.SecondsBetweenShots;
            return w.MaxShotDamage * EnemyDamage.Against(weapon) * w.MagazineSize / (w.MagazineSize * shot + w.ReloadSeconds);
        }

        [Test]
        public void AgainstDrones_EveryWeaponHoldsUpWithTheRifle()
        {
            var breacher = EnemyStats.For(EnemyKind.Breacher);
            for (int weapon = WeaponCatalog.WaspSidearm; weapon <= WeaponCatalog.MorrowLmg; weapon++)
            {
                var w = WeaponCatalog.Get(weapon);
                Assert.That(Lasting(weapon) / Lasting(WeaponCatalog.CorvinRifle), Is.InRange(0.7f, 1.25f), WeaponCatalog.DisplayNames[weapon]);
                double shots = System.Math.Ceiling(breacher.MaxHealth / EnemyDamage.Apply(breacher, w.MaxShotDamage * EnemyDamage.Against(weapon), 1f));
                Assert.That(shots, Is.LessThanOrEqualTo(1.5 * w.MagazineSize), WeaponCatalog.DisplayNames[weapon] + " on a Breacher's front");
            }
        }

        [Test]
        public void SpawnOrder_MatchesComposition_IsDeterministic_AndNeverOpensWithBreacher()
        {
            for (int wave = 1; wave <= 20; wave++)
            {
                var a = new EnemyKind[256];
                var c = new EnemyKind[256];
                int n = PveRun.SpawnOrder(wave, 7, a);
                Assert.That(PveRun.SpawnOrder(wave, 7, c), Is.EqualTo(n));
                Assert.That(n, Is.EqualTo(WaveRules.EnemyCount(wave)));
                WaveRules.Composition(wave, out int s, out int w, out int br);
                int cs = 0, cw = 0, cb = 0;
                for (int i = 0; i < n; i++)
                {
                    Assert.That(a[i], Is.EqualTo(c[i]));
                    if (a[i] == EnemyKind.Skitter) cs++; else if (a[i] == EnemyKind.Warden) cw++; else cb++;
                }
                Assert.That((cs, cw, cb), Is.EqualTo((s, w, br)));
                Assert.That(a[0], Is.Not.EqualTo(EnemyKind.Breacher));
            }
        }

        [Test]
        public void ANewDrone_IsIntroduced_UntilThePlayerGotPastItsWave()
        {
            Assert.That(WaveRules.Introduces(2, 0, out EnemyKind kind), Is.True);
            Assert.That(kind, Is.EqualTo(EnemyKind.Warden));
            Assert.That(WaveRules.Introduces(2, 2, out _), Is.True, "who fell in its wave hears it again");
            Assert.That(WaveRules.Introduces(2, 3, out _), Is.False);
            Assert.That(WaveRules.Introduces(4, 3, out kind), Is.True);
            Assert.That(kind, Is.EqualTo(EnemyKind.Breacher));
            Assert.That(WaveRules.Introduces(4, 5, out _), Is.False);
            foreach (int wave in new[] { 1, 3, 5, 8 }) Assert.That(WaveRules.Introduces(wave, 0, out _), Is.False, "wave " + wave);
        }

        [Test]
        public void FirstWaves_LeaveTimeForEachDrone_AndThenItGetsTighter()
        {
            Assert.That(WaveRules.SpawnInterval(1), Is.EqualTo(4f));
            Assert.That(WaveRules.DamageScale(1), Is.EqualTo(0.5f));
            Assert.That(WaveRules.DamageScale(3), Is.EqualTo(1f));
            for (int wave = 2; wave <= 20; wave++)
            {
                Assert.That(WaveRules.SpawnInterval(wave), Is.LessThanOrEqualTo(WaveRules.SpawnInterval(wave - 1)));
                Assert.That(WaveRules.SpawnInterval(wave), Is.GreaterThanOrEqualTo(0.75f * WaveRules.SpawnInterval(wave - 1)), "wave " + wave + " is a wall");
                Assert.That(WaveRules.SpawnInterval(wave), Is.GreaterThanOrEqualTo(0.6f));
                Assert.That(WaveRules.DamageScale(wave), Is.InRange(WaveRules.DamageScale(wave - 1), 1f));
            }
        }

        private static int RunWave(PveRun run, int guard = 100000)
        {
            int spawned = 0;
            while (guard-- > 0)
            {
                if (run.Tick(0.05f, out var k)) { spawned++; run.EnemyKilled(k); }
                if (run.Phase == PvePhase.Break && spawned > 0) break;
            }
            return spawned;
        }

        [Test]
        public void Run_StartsWithBreak_ThenSpawnsWholeWave_ThenBreaks()
        {
            var run = new PveRun(1);
            int started = 0, cleared = 0;
            run.WaveStarted += _ => started++;
            run.WaveCleared += _ => cleared++;
            run.Start();
            Assert.That(run.Phase, Is.EqualTo(PvePhase.Break));
            Assert.That(run.BreakRemaining, Is.EqualTo(PveRun.FirstBreakSeconds).Within(1e-4));

            int spawned = RunWave(run);
            Assert.That(spawned, Is.EqualTo(WaveRules.EnemyCount(1)));
            Assert.That((started, cleared), Is.EqualTo((1, 1)));
            Assert.That(run.Kills, Is.EqualTo(spawned));
            Assert.That(run.Score, Is.EqualTo(spawned * EnemyStats.For(EnemyKind.Skitter).ScoreValue));
            Assert.That(run.BreakRemaining, Is.EqualTo(WaveRules.BreakSeconds).Within(0.06));

            RunWave(run);
            Assert.That(run.Wave, Is.EqualTo(2));
        }

        [Test]
        public void Run_NeverExceedsMaxAlive()
        {
            var run = new PveRun(3);
            run.Start();
            for (int i = 0; i < 100000; i++)
            {
                bool spawned = run.Tick(0.05f, out var k);
                Assert.That(run.Alive, Is.LessThanOrEqualTo(PveRun.MaxAlive));
                if (run.Wave < 5) { if (spawned) run.EnemyKilled(k); continue; }
                if (run.Alive == PveRun.MaxAlive) return; // wave 5 has 14: the cap holds back the rest
            }
            Assert.Fail("cap was never reached in wave 5");
        }

        [Test]
        public void Run_PlayerDeath_EndsRun_AndStopsSpawning()
        {
            var run = new PveRun(1);
            bool over = false;
            run.GameOver += () => over = true;
            run.Start();
            run.DamagePlayer(60f);
            Assert.That(run.Phase, Is.Not.EqualTo(PvePhase.GameOver));
            run.DamagePlayer(60f);
            Assert.That(over && run.Phase == PvePhase.GameOver);
            Assert.That(run.Tick(10f, out _), Is.False);
        }

        [Test]
        public void Run_PlayerRegeneratesAfterDelay()
        {
            var run = new PveRun(1);
            run.Start();
            run.DamagePlayer(50f);
            run.Tick(PveHealth.RegenDelay - 0.1f, out _);
            Assert.That(run.Health.Current, Is.EqualTo(50f).Within(1e-4));
            for (int i = 0; i < 40; i++) run.Tick(0.05f, out _);
            Assert.That(run.Health.Current, Is.GreaterThan(50f));
        }
    
        [Test]
        public void Reset_ReturnsToIdle_AndStartBeginsFresh()
        {
            var run = new PveRun(2);
            run.Start();
            for (int i = 0; i < 200; i++) run.Tick(0.05f, out _);
            Assert.That(run.Phase, Is.EqualTo(PvePhase.Wave));
            run.Reset();
            Assert.That(run.Phase, Is.EqualTo(PvePhase.Idle));
            Assert.That(run.Tick(1f, out _), Is.False);
            run.Start();
            Assert.That((run.Wave, run.Alive, run.Kills, run.Phase), Is.EqualTo((0, 0, 0, PvePhase.Break)));
        }
    }
}
