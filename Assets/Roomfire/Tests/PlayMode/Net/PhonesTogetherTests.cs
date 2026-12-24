using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Roomfire.Core;
using Roomfire.Multiplayer;
using Roomfire.Weapons;
using UnityEngine;
using UnityEngine.TestTools;

namespace Roomfire.Tests.Net
{
    /// <summary>
    /// Several phones in one room, in one process over the loopback address. Everything between the trigger and the
    /// rules is the game's own: the room is opened and joined through Netcode, positions and shots travel, the host
    /// decides. What they do not have here is a camera each, so the sync code is taken as scanned.
    /// </summary>
    public sealed class PhonesTogetherTests
    {
        private sealed class Phone
        {
            public GameObject Root;
            public NetSession Session;
            public NetMatch Match;
            public Camera Eye;
            public WeaponController Weapon;
            public readonly PlayerInputState Input = new PlayerInputState();
            public readonly List<string> Came = new List<string>(), Left = new List<string>();
            public readonly List<HitConfirmKind> Confirmed = new List<HitConfirmKind>();
            public readonly List<KillEvent> Kills = new List<KillEvent>();
            public int Hurt;
            public MatchResult? Result;
            public string Ended;

            public void Enter()
            {
                Match = NetMatch.Create(Root.transform, Session, Eye, Weapon);
                Match.LocalDamaged += (_, __) => Hurt++;
                Match.HitConfirmed += (_, kind) => Confirmed.Add(kind);
                Match.KillReported += Kills.Add;
                Match.MatchEnded += r => Result = r;
            }

            /// <summary>Out of the room, as the game does it: the match's objects go with the session.</summary>
            public void Leave()
            {
                if (Match != null) UnityEngine.Object.Destroy(Match.gameObject);
                Match = null;
                Session.Leave();
            }
        }

        private static ushort _port = 7810;
        private readonly List<Phone> _phones = new List<Phone>();

        [SetUp]
        public void SetUp()
        {
            if (NetSession.LocalLanAddress() == null) Assert.Ignore("this machine has no address in a local network to open a room on");
            SharedOrigin.Anchor(Vector3.zero, Quaternion.identity);
            _port++;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            foreach (var p in _phones) if (p.Root != null) UnityEngine.Object.Destroy(p.Root);
            _phones.Clear();
            SharedOrigin.Reset();
            for (int i = 0; i < 5; i++) yield return null; // Netcode closes at the end of a frame
        }

        /// <summary>A phone held at <paramref name="at"/>, chest high and looking a little down, as one aims at a person.</summary>
        private Phone Take(Vector3 at, Vector3 towards)
        {
            var p = new Phone { Root = new GameObject("Phone" + _phones.Count) };
            _phones.Add(p);
            p.Eye = new GameObject("Eye").AddComponent<Camera>();
            p.Eye.enabled = false;
            p.Eye.transform.SetParent(p.Root.transform, false);
            p.Eye.transform.SetPositionAndRotation(at, Quaternion.LookRotation(towards - at));
            p.Weapon = p.Root.AddComponent<WeaponController>();
            p.Weapon.Init(p.Eye, p.Input, WeaponDefinition.CreateRuntimeDefault(WeaponCatalog.CorvinRifle));
            p.Weapon.InfiniteReserve = false;
            p.Weapon.CatalogStats = true;
            p.Session = p.Root.AddComponent<NetSession>();
            p.Session.PlayerJoined += (_, name) => p.Came.Add(name);
            p.Session.PlayerLeft += (_, name) => p.Left.Add(name);
            p.Session.Joined += p.Enter;
            p.Session.Ended += why => p.Ended = why;
            return p;
        }

        private static readonly Vector3 HostStands = new Vector3(0f, 1.45f, 0f), GuestStands = new Vector3(0f, 1.45f, 3f);

        private Phone Open(string name)
        {
            var p = Take(HostStands, GuestStands + new Vector3(0f, -0.35f, 0f));
            Assert.IsTrue(p.Session.Host(name, PlayerFlags.None, _port), "the room does not open");
            p.Enter();
            return p;
        }

        private static void Join(Phone p, Phone host, string name, string code = null)
        {
            var info = host.Session.HostInfo;
            info.Ip = "127.0.0.1";
            if (code != null) info.Code = code;
            Assert.IsTrue(p.Session.Connect(info, name, PlayerFlags.None), "no attempt was made to join");
        }

        private Phone Join(Phone host, string name, Vector3 at)
        {
            var p = Take(at, HostStands + new Vector3(0f, -0.35f, 0f));
            Join(p, host, name);
            return p;
        }

        private static IEnumerator Until(Func<bool> done, float seconds, string otherwise)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (!done())
            {
                if (Time.realtimeSinceStartupAsDouble > end) Assert.Fail(otherwise);
                yield return null;
            }
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator TwoFriendsPlayAMatch()
        {
            var host = Open("DANA");
            var guest = Join(host, "NOAM", GuestStands);
            yield return Until(() => guest.Match != null, 10f, "the guest is never let in: " + guest.Ended);
            Assert.AreEqual(0, host.Session.LocalPlayerId);
            Assert.AreEqual(1, guest.Session.LocalPlayerId);
            CollectionAssert.AreEqual(new[] { "DANA", "NOAM" }, host.Came);
            CollectionAssert.AreEquivalent(new[] { "DANA", "NOAM" }, guest.Came);
            yield return Until(() => guest.Session.Clock.Synced, 5f, "the host's clock is never known");
            Assert.AreEqual(host.Session.Now, guest.Session.Now, 0.05, "the two clocks differ");

            host.Match.HostStart(GameModeKind.TeamDeathmatch);
            yield return Until(() => guest.Match.Phase == MatchPhase.Running, 5f, "the guest hears of no match");
            Assert.AreEqual(GameModeKind.TeamDeathmatch, guest.Match.Mode);
            Assert.AreEqual(host.Match.StartsAt, guest.Match.StartsAt, 1e-6, "GO is not at one time");
            Assert.AreEqual(Team.Alpha, guest.Match.Views[0].Team);
            Assert.AreEqual(Team.Bravo, guest.Match.Local.Team);

            // Each sees the other where they stand.
            yield return Until(() => guest.Match.Remotes[0].Tracked && host.Match.Remotes[1].Tracked, 5f, "no positions arrive");
            Assert.Less(Vector3.Distance(guest.Match.Remotes[0].DevicePosition, HostStands), 0.02f);
            Assert.Less(Vector3.Distance(host.Match.Remotes[1].DevicePosition, GuestStands), 0.02f);

            // Nobody shoots before GO.
            host.Input.FireHeld = true;
            yield return null;
            yield return null;
            Assert.IsFalse(host.Weapon.enabled, "the weapon fires during the countdown");
            host.Input.FireHeld = false;
            yield return Until(() => guest.Match.IsLive && !guest.Match.Local.Protected && !guest.Match.Views[0].Protected, 12f, "the match never gets going");

            // One hit from the host; then the guest shoots until the host is down.
            host.Input.FireHeld = true;
            yield return Until(() => guest.Hurt > 0, 5f, "the host's shots do not reach the guest");
            host.Input.FireHeld = false;
            yield return Until(() => guest.Match.Local.Health < 100f, 1f, "hit, and still at full health");

            // A phone that has lost the room says nothing about where it is: it is not hit there, and does not shoot.
            guest.Match.Lost = true;
            yield return Until(() => !host.Match.Remotes[1].Tracked, 3f, "a lost phone still stands somewhere");
            int hurt = guest.Hurt;
            host.Input.FireHeld = guest.Input.FireHeld = true;
            for (double end = Time.realtimeSinceStartupAsDouble + 0.5; Time.realtimeSinceStartupAsDouble < end;) yield return null;
            host.Input.FireHeld = guest.Input.FireHeld = false;
            Assert.IsFalse(guest.Weapon.enabled, "it shoots from nowhere");
            Assert.AreEqual(0, host.Hurt);
            guest.Match.Lost = false;
            yield return Until(() => host.Match.Remotes[1].Tracked, 3f, "it knows where it is again, and nobody sees it");
            Assert.AreEqual(hurt, guest.Hurt, "hit where nobody knew it to be");

            guest.Input.FireHeld = true;
            yield return Until(() => guest.Kills.Count > 0 && host.Kills.Count > 0, 8f, "the guest's shots never count");
            guest.Input.FireHeld = false;
            Assert.AreEqual(1, host.Kills[0].KillerId);
            Assert.AreEqual(0, host.Kills[0].VictimId);
            Assert.That(host.Hurt, Is.GreaterThanOrEqualTo(2), "down with one bullet");
            CollectionAssert.Contains(guest.Confirmed, HitConfirmKind.Hit);
            CollectionAssert.Contains(guest.Confirmed, HitConfirmKind.Elimination);
            Assert.AreEqual(guest.Confirmed.Count, NetMatch.Waits.Count, "not every hit was timed");
            Debug.Log("[ROOMFIRE] Hits confirmed in this process: " + NetMatch.Waits);
            Assert.Less(NetMatch.Waits.Within(0.5f), 250f, "the host's word comes late"); // a slow test machine, not a phone
            yield return Until(() => guest.Match.ScoreBravo == 1 && host.Match.ScoreBravo == 1, 3f, "the score differs");
            Assert.AreNotEqual(LifeState.Alive, host.Match.Local.Life);
            Assert.AreEqual(1, guest.Match.Local.Kills);
            Assert.AreEqual(Team.Bravo, guest.Match.Standing().WinningTeam, "were it over now");
            Assert.AreEqual(1, guest.Match.Standing().MvpId);

            // The guest leaves: nobody is left to play against.
            guest.Leave();
            yield return Until(() => host.Result.HasValue, 5f, "the match goes on against nobody");
            CollectionAssert.AreEqual(new[] { "NOAM" }, host.Left);
            Assert.AreEqual(Team.Bravo, host.Result.Value.WinningTeam, "not by the score");
            Assert.IsNull(host.Ended, "the host's room closed");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator FriendsComeInMidMatchAndComeBack()
        {
            var host = Open("DANA");
            var noam = Join(host, "NOAM", GuestStands);
            yield return Until(() => noam.Match != null, 10f, "the guest is never let in: " + noam.Ended);
            host.Match.HostStart(GameModeKind.TeamDeathmatch);

            // Two late ones: the first makes the teams uneven, so the second must go to the smaller one.
            var maya = Join(host, "MAYA", new Vector3(1.5f, 1.45f, 3f));
            yield return Until(() => maya.Match != null && maya.Match.Phase == MatchPhase.Running && maya.Match.Local.Team != Team.None, 10f, "the late one is not in the match");
            Assert.AreEqual(Team.Alpha, maya.Match.Local.Team);
            Assert.AreEqual(host.Match.StartsAt, maya.Match.StartsAt, 1e-6);
            Assert.AreEqual(GameModeKind.TeamDeathmatch, maya.Match.Mode);
            var adam = Join(host, "ADAM", new Vector3(-1.5f, 1.45f, 3f));
            yield return Until(() => adam.Match != null && adam.Match.Local.Team != Team.None, 10f, "the second late one is not in the match");
            Assert.AreEqual(Team.Bravo, adam.Match.Local.Team);
            CollectionAssert.Contains(noam.Came, "ADAM", "the others do not hear who came");

            // Noam's phone is gone without a word, and they come back on a new connection.
            noam.Match.enabled = false;
            double gone = Time.realtimeSinceStartupAsDouble + 2.3;
            while (Time.realtimeSinceStartupAsDouble < gone) yield return null;
            var again = Join(host, "NOAM", GuestStands);
            yield return Until(() => again.Match != null && again.Match.Local.Team != Team.None, 10f, "whoever comes back is not in the match");
            Assert.AreEqual(Team.Bravo, again.Match.Local.Team, "not their own team");
            yield return Until(() => noam.Ended != null, 5f, "the old connection stays");
            Assert.AreEqual(RoomEnd.CameBack, noam.Ended);
            Assert.AreEqual(MatchPhase.Running, host.Match.Phase);
            yield return Until(() => host.Match.HostMatch.Players.Count == 4 && maya.Session.Players.Count == 4, 5f, "somebody is counted twice");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator WhoIsTurnedAwayHearsWhy()
        {
            var host = Open("DANA");
            var guest = Take(GuestStands, HostStands);
            Join(guest, host, "NOAM", code: "ZZZZZZ");
            yield return Until(() => guest.Ended != null, 10f, "a wrong code is not refused");
            Assert.AreEqual(RoomEnd.WrongCode, guest.Ended);
            Assert.IsNull(guest.Match);

            // The same phone tries again with the right one.
            guest.Ended = null;
            for (int i = 0; i < 5; i++) yield return null;
            Join(guest, host, "NOAM");
            yield return Until(() => guest.Match != null, 10f, "refused with the right code: " + guest.Ended);
            CollectionAssert.AreEqual(new[] { "DANA", "NOAM" }, host.Came);

            // Search & Destroy has no way back in, so nobody comes in either.
            host.Match.HostStart(GameModeKind.SearchAndDestroy);
            var late = Join(host, "MAYA", new Vector3(1.5f, 1.45f, 3f));
            yield return Until(() => late.Ended != null, 10f, "somebody came into Search and Destroy");
            Assert.AreEqual(RoomEnd.InMatch, late.Ended);

            // The host closes the room, then opens another one on the same phone.
            host.Leave();
            yield return Until(() => guest.Ended != null, 10f, "the guest does not hear that the room is closed");
            Assert.AreEqual(RoomEnd.HostLeft, guest.Ended);
            // The results on the guest's phone still know who they are about.
            Assert.IsTrue(guest.Match.Standing().Draw);
            Assert.AreEqual("NOAM", guest.Session.NameOf(guest.Session.LocalPlayerId));
            guest.Leave();
            Assert.AreEqual(-1, guest.Session.LocalPlayerId);
            for (int i = 0; i < 5; i++) yield return null;
            Assert.IsTrue(host.Session.Host(NetSession.NoName, PlayerFlags.None, _port), "no second room");
            host.Enter();
            // Neither of them has chosen a name this time.
            Join(guest, host, NetSession.NoName);
            yield return Until(() => guest.Match != null, 10f, "nobody gets into the second room: " + guest.Ended);
            foreach (var p in new[] { host, guest })
                CollectionAssert.AreEqual(new[] { "PLAYER", "PLAYER 2" }, new[] { p.Session.NameOf(0), p.Session.NameOf(1) });
            Assert.IsNull(host.Ended);
        }

        [Test]
        public void TheSyncCodeKeepsItsHeadingDownToTheTable()
        {
            for (float yaw = 0f; yaw < 360f; yaw += 45f)
                for (float lean = -30f; lean <= 90f; lean += 10f)
                {
                    var phone = Quaternion.Euler(lean, yaw, 0f); // its camera; the screen faces the other way
                    var heading = OriginMarker.Heading(phone * Vector3.right, phone * Vector3.back);
                    Assert.Less(Vector3.Angle(heading, Quaternion.Euler(0f, yaw, 0f) * Vector3.back), 0.1f, "yaw " + yaw + ", leaning " + lean);
                }
        }
    }
}
