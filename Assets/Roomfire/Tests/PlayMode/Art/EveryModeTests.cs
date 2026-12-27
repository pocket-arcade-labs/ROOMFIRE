using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Roomfire.Core;
using Roomfire.Multiplayer;
using Roomfire.Tests.UiV2;
using Roomfire.UI;
using Roomfire.UI.V2;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Roomfire.Tests.Art
{
    /// <summary>
    /// An evening in one room: a host and a friend play every mode but Team Deathmatch (<see cref="WholeGameTests"/>
    /// has that one), one after the other. Each is picked on the game's own screens, started, played for what it is
    /// about by walking to the places and shooting, and ended by its own limit, which is lowered so that it comes soon.
    /// What goes wrong in one mode is noted, and the evening goes on with the next.
    /// </summary>
    [PrebuildSetup(typeof(WeaponSnapshotTests))]
    public sealed class EveryModeTests : PlayedGame
    {
        private readonly List<string> _wrong = new List<string>();
        private readonly Ear _ear = new Ear();
        private NetMatch _match;
        private Transform _body;

        [UnityTest, Timeout(1200000)]
        public IEnumerator TheOtherSixInOneRoom()
        {
            if (NetSession.LocalLanAddress() == null) Assert.Ignore("this machine has no address in a local network to open a room on");
            _wrong.Clear();
            yield return Accept(false);
            _ear.Speaker = UiFeedback.Sound;
            UiFeedback.Sound = _ear;
            yield return OpenARoom();
            yield return Play(GameModeKind.FreeForAll, FreeForAll, "NOAM WINS");
            yield return Play(GameModeKind.GunGame, GunGame, "VICTORY");
            yield return Play(GameModeKind.Domination, Domination, "VICTORY"); // with the weapon of the loadout again
            yield return Play(GameModeKind.CaptureTheFlag, CaptureTheFlag, "VICTORY");
            yield return Play(GameModeKind.KillConfirmed, KillConfirmed, "VICTORY");
            yield return Play(GameModeKind.SearchAndDestroy, SearchAndDestroy, "VICTORY");
            Assert.IsEmpty(_wrong, string.Join("\n", _wrong));
            NoFaults();
        }

        /// <summary>
        /// The same evening three times over: a run, a room, a match in it, and home again. What there is one more of after
        /// each of them adds up for as long as people play, until the phone closes the game for it.
        /// </summary>
        [UnityTest, Timeout(1200000)]
        public IEnumerator AnEveningLeavesNothingBehind()
        {
            if (NetSession.LocalLanAddress() == null) Assert.Ignore("this machine has no address in a local network to open a room on");
            yield return Accept(true);
            var after = new Dictionary<string, int>[3];
            for (int i = 0; i < after.Length; i++)
            {
                double from = Time.realtimeSinceStartupAsDouble;
                Eye.SetPositionAndRotation(new Vector3(0f, Eyes, 0f), Quaternion.identity);
                yield return ARun();
                yield return OpenARoom();
                yield return FromTheLobby(GameModeKind.TeamDeathmatch, AShortMatch, "VICTORY");
                yield return EverybodyGoes();
                yield return Wait(1f);
                after[i] = Things();
                Debug.Log("[evening] " + (i + 1) + ": " + (Time.realtimeSinceStartupAsDouble - from).ToString("0") + " s, " + after[i].Values.Sum() + " things, "
                    + GC.GetTotalMemory(true) / 1024 + " KB of scripts' memory, " + Profiler.GetTotalAllocatedMemoryLong() / 1048576 + " MB of the engine's");
            }
            var more = new List<string>();
            foreach (var thing in after[2])
            {
                after[0].TryGetValue(thing.Key, out int first);
                after[1].TryGetValue(thing.Key, out int second);
                if (second > first && thing.Value > second) more.Add(thing.Key + ": " + first + ", " + second + ", " + thing.Value);
            }
            Assert.IsEmpty(more, "more after every evening:\n" + string.Join("\n", more));
            NoFaults();
        }

        /// <summary>What the engine holds, counted by kind and name; numbers in a name are left out, as they differ from one to the next.</summary>
        private static Dictionary<string, int> Things()
        {
            var there = new Dictionary<string, int>();
            foreach (var kind in new[] { typeof(Texture), typeof(Mesh), typeof(Material), typeof(AudioClip), typeof(GameObject), typeof(ScriptableObject) })
                foreach (var o in Resources.FindObjectsOfTypeAll(kind))
                {
                    string name = o.GetType().Name + " " + System.Text.RegularExpressions.Regex.Replace(o.name, "[0-9]+", "#");
                    there.TryGetValue(name, out int n);
                    there[name] = n + 1;
                }
            return there;
        }

        /// <summary>Defend the Room until the first drone falls.</summary>
        private IEnumerator ARun()
        {
            yield return Press(Labelled("home.pve"), "DEFEND THE ROOM");
            yield return InPlay();
            yield return Until(() => Nearest() != null, 60f, "no drone comes");
            var drone = Nearest();
            Hold(true);
            for (double end = Time.realtimeSinceStartupAsDouble + 40.0; drone != null && drone.IsAlive; )
            {
                if (Time.realtimeSinceStartupAsDouble > end) Fail("the drone does not fall");
                Look(drone.transform.position);
                yield return null;
            }
            Hold(false);
            yield return LeaveByMenu();
            yield return At(RfMenu.Home);
        }

        /// <summary>Both go down once, and then the friend again.</summary>
        private IEnumerator AShortMatch()
        {
            Meet(0.3f, 1.1f);
            yield return TakeOut();
            yield return Until(FriendIsIn, 10f, "the friend stands in their ring and does not come back in");
            yield return GoDown();
            Stand(Along(0.05f));
            yield return Until(() => _match.Local.Life == LifeState.Alive, 10f, "in their own ring and not back in");
            Rules.ScoreLimit = 2;
            yield return TakeOut();
        }

        private IEnumerator EverybodyGoes()
        {
            _friend.Leave();
            UnityEngine.Object.Destroy(_friend.Weapon.Definition);
            UnityEngine.Object.Destroy(_body.GetComponentInChildren<Renderer>().sharedMaterial);
            UnityEngine.Object.Destroy(_friend.Root);
            _friend = null;
            yield return Until(() => Menu.State.Players.Count == 1, 10f, "the friend is still in the lobby");
            yield return Press(Menu.Shell.TopBand.Q<RfIconButton>(), "the way out of the lobby");
            yield return Confirm();
            yield return At(RfMenu.Friends);
            yield return Press(Menu.Shell.TopBand.Q<RfIconButton>(), "the way back from PLAY WITH FRIENDS");
            yield return At(RfMenu.Home);
        }

        // ------------------------------------------------------------------ the modes

        private IEnumerator FreeForAll()
        {
            Rules.ScoreLimit = 2;
            Assert.AreEqual("YOU", Text("mp-score-own-label"));
            Meet(0.3f, 1.1f);
            yield return TakeOut();
            yield return Until(() => Scores("1", "0"), 3f, "the score does not say so");
            yield return Until(FriendIsIn, 10f, "the friend stands in a ring and does not come back in");

            // Between the rings, where nobody comes back in. Either will do: the one across the room as well.
            Meet(0.5f, 1.25f);
            yield return GoDown();
            yield return Until(() => _match.Local.Life == LifeState.WalkingBack, 5f, "the kill-cam does not end");
            yield return Until(() => Text("mp-dead-hint").Contains("EITHER BASE RING"), 3f, "nothing says where to come back in");
            Picture("mode_ffa.png");
            Stand(Along(0.85f, 0.7f));
            yield return Until(() => _match.Local.Life == LifeState.Alive, 10f, "in a ring and not back in");
            yield return Until(() => Scores("1", "1"), 3f, "the rival's score does not show");
            Meet(0.3f, 1.1f);
            yield return GoDown();
        }

        private IEnumerator GunGame()
        {
            Meet(0.3f, 1.1f);
            var ladder = WeaponCatalog.GunGameLadder;
            for (int i = 0; i < ladder.Length; i++)
            {
                int rung = i;
                yield return Until(() => Gun.Definition.Id == ladder[rung], 5f, WeaponCatalog.DisplayNames[ladder[rung]] + " does not come into the hands");
                yield return Until(FriendIsIn, 10f, "the friend stands in a ring and does not come back in");
                if (rung == 2) Picture("mode_gun.png");
                yield return TakeOut();
            }
        }

        private IEnumerator Domination()
        {
            var o = _match.Objectives;
            var zones = _match.Layout.Zones;
            Stand(World(zones[0]));
            Put(World(zones[2]));
            Face();
            yield return Until(() => Says("A OPEN (ALPHA") && Says("C OPEN (BRAVO"), 4f, "nothing says who takes A and C");
            yield return Until(() => Says("A ALPHA   B OPEN   C BRAVO"), 8f, "standing in a zone does not take it");
            Picture("mode_dom.png");

            // Both in the middle one: nobody gets it.
            Stand(World(zones[1]) + Aside(-0.5f));
            yield return Until(() => o.ZoneProgress[1] > 0.2f, 5f, "the middle zone is not taken");
            Put(World(zones[1]) + Aside(0.5f));
            yield return Wait(0.5f);
            float stuck = o.ZoneProgress[1];
            yield return Wait(1f);
            Assert.AreEqual(stuck, o.ZoneProgress[1], 1e-3f, "with both sides in it a zone still changes hands");
            Put(World(zones[2]));
            _ear.News = "";
            yield return Until(() => o.ZoneOwner[1] == Team.Alpha, 8f, "alone in it again, and it does not go on");
            yield return Hears("+", "a zone of ours");
            Assert.Greater(_match.ScoreBravo, 0, "a zone that is held scores nothing");
            Stand(World(zones[0]) + Aside(0.5f)); // past the middle flag
            Put(World(zones[2]) + Aside(0.5f));
            Face();
            yield return Rewards();
            Rules.ScoreLimit = _match.HostMatch.TeamScore(Team.Alpha) + 5;
        }

        /// <summary>What three, five and seven in a row bring, here all at once: a button for each, and each does its work.</summary>
        private IEnumerator Rewards()
        {
            _match.HostMatch.Get(_match.Session.LocalPlayerId).EarnedStreakMask =
                1 << (int)Killstreak.RoomScan | 1 << (int)Killstreak.Overcharge | 1 << (int)Killstreak.SentryDrop;
            VisualElement scan = Named("mp-streak-1"), over = Named("mp-streak-2"), turret = Named("mp-streak-3");
            yield return Until(() => Shown(scan) && Shown(over) && Shown(turret), 3f, "what was earned has no button");
            yield return Wait(0.3f);
            Picture("mode_streaks.png");
            Assert.AreEqual(scan.panel.visualTree.worldBound.center.y, (scan.worldBound.yMin + turret.worldBound.yMax) / 2f, 8f, "the rewards are not at the middle of the edge");
            Assert.IsFalse(turret.worldBound.Overlaps(Named("btn-reload").worldBound), "a reward lies over RELOAD");
            yield return Press(scan, "ROOM SCAN");
            yield return Until(() => Text("mp-feed-0").Contains("CALLED ROOM SCAN") && !Shown(scan), 3f, "nobody hears of the scan");
            Picture("mode_scan.png");
            Look(Along(-1f, 0.5f) + Vector3.up * Eyes);
            yield return Wait(0.5f);
            Picture("mode_scan_behind.png");
            Face();
            yield return Press(over, "OVERCHARGE");
            yield return Until(() => Shown(Named("mp-overcharge")) && !Shown(over), 3f, "nothing shows that shots count for more");
            int before = _match.HostMatch.Get(Them).Deaths;
            yield return Press(turret, "SENTRY");
            yield return Until(() => Text("mp-feed-0").Contains("CALLED A SENTRY") && !Shown(turret), 3f, "nobody hears of the turret");
            Look(Along(0.45f, 0.5f));
            yield return Wait(1f);
            Picture("mode_rewards.png");
            yield return Until(() => _match.HostMatch.Get(Them).Deaths > before, 20f, "the turret leaves the friend alone");
            yield return Until(() => Text("mp-feed-0").Contains("[SENTRY]"), 3f, "nothing says that it was the turret");
        }

        private IEnumerator CaptureTheFlag()
        {
            Rules.ScoreLimit = 2;
            // Theirs, and home with it.
            Meet(0.78f, 1.2f);
            yield return Until(() => Says("ENEMY FLAG WITH YOU: GET HOME"), 3f, "their flag is not taken");
            yield return Hears("+", "their flag in our hands");
            Stand(Along(0.2f));
            yield return Until(() => Scores("1", "0"), 3f, "a flag that is brought home does not count");
            yield return Hears("+", "their flag brought home");

            // They take ours. Theirs does not count until ours is back.
            Stand(Along(0.5f, -0.6f));
            Put(Along(0.15f, 0.4f));
            yield return Until(() => Says("YOUR FLAG TAKEN BY NOAM"), 3f, "nothing says that our flag is gone");
            yield return Hears("-", "our flag in their hands");
            Put(Along(0.45f, 0.6f));
            Stand(Along(0.85f, -0.3f));
            yield return Until(() => Says("ENEMY FLAG WITH YOU"), 3f, "their flag is not taken a second time");
            Stand(Along(0.2f, -0.5f));
            yield return Wait(0.8f);
            Assert.AreEqual(1, _match.ScoreAlpha, "a flag counts although their own is away");
            Face();
            _friend.Eye.transform.rotation = Quaternion.LookRotation(Along(1f) - Along(0f)); // on the way home, our flag on the back
            Put(Along(0.45f, 0.6f));
            yield return Wait(0.3f);
            Picture("mode_ctf.png");
            yield return TakeOut();
            yield return Until(() => Says("YOUR FLAG DROPPED"), 3f, "whoever goes down keeps the flag");
            Stand(Along(0.45f, 0.6f));
            yield return Until(() => Says("YOUR FLAG HOME"), 3f, "a touch does not bring our flag back");
            Stand(Along(0.2f));
        }

        private IEnumerator KillConfirmed()
        {
            Rules.ScoreLimit = 2;
            Meet(0.2f, 0.8f);
            yield return TakeOut();
            yield return Until(() => Says("1 TAG ON THE FLOOR"), 3f, "no tag falls");
            Assert.AreEqual(0, _match.ScoreAlpha, "it counts before the tag is picked up");
            Put(Along(1.2f, 0.4f));
            Look(Along(0.8f) + Vector3.up * 0.8f);
            yield return Wait(0.3f);
            Picture("mode_kc.png");
            Stand(Along(0.8f));
            yield return Until(() => Scores("1", "0"), 3f, "a tag that is picked up does not count");
            yield return Hears("+", "a tag of theirs");

            // Ours, taken back before they get it.
            yield return Until(FriendIsIn, 10f, "the friend stands in their ring and does not come back in");
            Stand(Along(0.5f, -0.3f));
            yield return GoDown();
            yield return Until(() => Says("1 TAG ON THE FLOOR"), 3f, "no tag of ours falls");
            Stand(Along(0.05f, 0.3f));
            yield return Until(() => _match.Local.Life == LifeState.Alive, 10f, "in their own ring and not back in");
            Stand(Along(0.5f, -0.3f));
            yield return Until(() => Says("PICK UP TAGS"), 3f, "our own tag stays on the floor");
            Assert.AreEqual(0, _match.ScoreBravo, "a tag that was taken back counts for them");
            yield return Hears("+", "our own tag");
            yield return TakeOut();
            Stand(Along(1.2f, 0.4f));
        }

        private IEnumerator SearchAndDestroy()
        {
            Rules.ScoreLimit = 2;
            var o = _match.Objectives;

            // The first round is ours to attack: planted, and defused.
            Meet(0.3f, 1.1f);
            yield return Until(() => Says("ROUND 1   ATTACK: PLANT AT A OR B"), 3f, "nothing says who attacks");
            Assert.IsFalse(Shown(Named("mp-interact")), "it can be planted anywhere");
            Vector3 site = World(_match.Layout.SitesFor(Team.Alpha)[0]);
            Assert.Less(Vector3.Distance(site, Along(1f)), Vector3.Distance(site, Along(0f)), "the sites are at the end of whoever attacks");
            yield return Plant(site);
            yield return Until(() => Says("BOMB PLANTED AT A: PROTECT IT"), 3f, "nothing says that it stands");
            yield return Hears("+", "our bomb");
            Stand(Along(0.45f));
            Look(site + Vector3.up * 0.3f);
            yield return Wait(0.3f);
            Picture("mode_snd.png");
            Put(site);
            _friend.Match.SetInteract(true);
            yield return Until(() => _match.Phase == MatchPhase.RoundOver, 12f, "the friend cannot defuse it");
            _friend.Match.SetInteract(false);
            yield return Until(() => Scores("0", "1"), 3f, "a defused bomb does not win the round");
            yield return Hears("-", "a round that is lost");

            // Everybody back to their ring first; then 3, 2, 1 again.
            yield return Until(() => Says("ROUND 1 LOST. WALK BACK TO YOUR BASE RING"), 3f, "nothing says where to go between the rounds");
            Look(Along(1f));
            yield return Until(() => ((WayMarks)Named("mp-ways")).Shows, 3f, "nothing shows the way to their ring");
            yield return Wait(0.3f);
            Picture("mode_snd_between.png");
            yield return Wait(0.3f); // a picture can take seconds, and the friend sends nothing meanwhile: who is not heard holds nobody up
            Stand(Along(0.1f));
            yield return Until(() => Says("WAIT HERE FOR THE OTHERS"), 3f, "in their ring, and it still says to go there");
            yield return Until(() => _match.Session.Now > _match.HostMatch.RoundEndTime + Match.RoundIntermissionSeconds + 0.5, 10f, "the break does not pass");
            yield return Wait(0.3f);
            Assert.AreEqual(MatchPhase.RoundOver, _match.Phase, "the next round begins with the friend beside the bomb site");
            yield return NextRound("ROUND 2   DEFEND A AND B");

            // Sides have changed, and the sites are at our end now. Nobody of theirs is left: the round is ours.
            Vector3 ours = World(_match.Layout.SitesFor(o.Attacking)[0]);
            Assert.Less(Vector3.Distance(ours, Along(0f)), Vector3.Distance(ours, Along(1f)), "the sites are at the end of whoever attacks");
            yield return TakeOut();
            yield return Until(() => _match.Phase == MatchPhase.RoundOver && Scores("1", "1"), 3f, "nobody is left to attack, and the round goes on");
            yield return Hears("+", "a round that is won");
            Assert.IsTrue(Says("ROUND 2 WON. "), "nothing says whose the round is");

            // The third: planted, and it goes off.
            yield return NextRound("ROUND 3   ATTACK: PLANT AT A OR B");
            Rules.BombFuseSeconds = 3;
            yield return Plant(World(_match.Layout.SitesFor(Team.Alpha)[1]));
            Stand(Along(0.3f));
        }

        /// <summary>Both back in their rings, the countdown, and what it says there is to do.</summary>
        private IEnumerator NextRound(string task)
        {
            Meet(0.1f, 1f);
            yield return Until(() => Shown(Named("mp-count")), 8f, "both are back in their rings, and nobody counts down");
            yield return Until(() => Says(task), 2f, "the countdown does not say \"" + task + "\"");
            Assert.IsFalse(Gun.enabled, "the weapon fires before GO");
            Assert.IsFalse(Shown(Named("mp-dead")), "somebody is still out in the new round");
            yield return Until(() => _match.IsLive, 6f, "there is no GO");
            Unprotect();
        }

        private IEnumerator Plant(Vector3 site)
        {
            Stand(site);
            yield return Until(() => Shown(Named("mp-interact")) && Text("mp-interact-label") == "HOLD TO PLANT", 3f, "in a site, and there is no button to plant");
            UiV2ShellTests.Send(Named("mp-interact"), EventType.MouseDown);
            yield return Until(() => _match.Objectives.Planted, 8f, "it is held and nothing is planted");
            yield return Until(() => !Shown(Named("mp-interact")), 3f, "it is planted, and the button stays");
        }

        // ------------------------------------------------------------------ an evening

        private IEnumerator OpenARoom()
        {
            yield return Press(Labelled("home.friends"), "PLAY WITH FRIENDS");
            yield return At(RfMenu.Friends);
            Menu.Shell.Current.Q<TextField>().value = "DANA";
            yield return Press(Labelled("friends.host"), "HOST");
            yield return At(RfMenu.Lobby);
            _match = _root.Mp.GetComponentInChildren<NetMatch>();
            _friend = Friend.At(new Vector3(0f, Eyes, 2f), Chest(new Vector3(0f, Eyes, 0f)));
            _body = new GameObject("Body").transform;
            _body.SetParent(_friend.Root.transform, false);
            Figure(_body, Vector3.zero);
            _friend.Join(_root.Mp.GetComponentInChildren<NetSession>(), "NOAM");
            yield return Until(() => Menu.State.Players.Count == 2, 15f, "the friend is not in the lobby");

            yield return Press(Menu.Shell.PrimaryButton, "SHOW SYNC CODE");
            yield return Until(() => Shown(Named("mp-marker-done")), 5f, "the sync code does not show");
            yield return Press(Named("mp-marker-done"), "DONE");
            yield return At(RfMenu.Lobby);
            yield return Press(Menu.Shell.PrimaryButton, "PLACE THE BASES");
            yield return At(RfMenu.Bases);
            Eye.rotation = Quaternion.LookRotation(new Vector3(0f, -1f, -1f));
            yield return Press(Menu.Shell.PrimaryButton, "PLACE, for the first base");
            Eye.rotation = Quaternion.LookRotation(new Vector3(0f, -1f, 1f));
            yield return Wait(0.3f);
            yield return Press(Menu.Shell.PrimaryButton, "PLACE, for the second base");
            yield return At(RfMenu.Lobby);
        }

        /// <summary>One mode from the lobby to the results and back, whatever happens in it.</summary>
        private IEnumerator Play(GameModeKind mode, Func<IEnumerator> match, string result)
        {
            double from = Time.realtimeSinceStartupAsDouble;
            int before = _wrong.Count;
            yield return Noting(mode, FromTheLobby(mode, match, result));
            if (_wrong.Count > before) yield return Noting(mode, BackToTheLobby());
            Debug.Log("[modes] " + mode + (_wrong.Count > before ? " went wrong" : " played") + " in " + (Time.realtimeSinceStartupAsDouble - from).ToString("0") + " s");
        }

        private IEnumerator FromTheLobby(GameModeKind mode, Func<IEnumerator> match, string result)
        {
            yield return Press(Labelled("lobby.change_mode"), "CHANGE MODE");
            yield return At(RfMenu.Modes);
            yield return Press(Menu.Shell.Current.Query<RfModeCard>().AtIndex((int)mode), RfMenuModes.Name(mode));
            yield return Press(Menu.Shell.PrimaryButton, "the button that takes the mode");
            yield return At(RfMenu.Lobby);
            Assert.AreEqual(mode, Menu.State.Mode);
            yield return Press(Menu.Shell.PrimaryButton, "START");
            yield return InPlay();
            Assert.AreEqual(mode, _match.Mode);
            if (Shown(Named("mp-count"))) Assert.IsTrue(Says(UiText.Caps(RfMenuModes.Goal(mode))), "nothing says what ends the match");
            if (mode != GameModeKind.GunGame)
                yield return Until(() => Gun.Definition.Id == WeaponCatalog.CorvinRifle, 3f, "not the weapon of the loadout");
            yield return Until(() => _match.IsLive, 10f, "there is no GO");
            _ear.News = "";
            Rules.KillCamSeconds = Rules.RespawnHoldSeconds = 0.6;
            Rules.SpawnProtectionSeconds = 0.3;
            Unprotect();

            yield return match();
            yield return Until(() => Menu.Current == RfMenu.Results, 15f, "the limit is reached and the match goes on");
            yield return At(RfMenu.Results);
            Assert.AreEqual(result, Menu.State.ResultTitle);
            yield return Press(Menu.Shell.PrimaryButton, "BACK TO THE ROOM");
            yield return At(RfMenu.Lobby);
            Assert.AreEqual(2, Menu.State.Players.Count);
        }

        private IEnumerator BackToTheLobby()
        {
            Hold(false);
            _friend.Input.FireHeld = false;
            _friend.Match.SetInteract(false);
            if (Menu.Current == null) _match.HostMatch.EndMatch();
            yield return Wait(1f);
            if (Menu.Current == RfMenu.Modes) yield return Back();
            if (Menu.Current == RfMenu.Results) yield return Press(Menu.Shell.PrimaryButton, "BACK TO THE ROOM");
            yield return At(RfMenu.Lobby);
        }

        /// <summary>Walks through what is played, step by step; what is thrown on the way ends it and is noted.</summary>
        private IEnumerator Noting(GameModeKind mode, IEnumerator what)
        {
            var steps = new Stack<IEnumerator>();
            steps.Push(what);
            while (steps.Count > 0)
            {
                object step = null;
                bool more;
                try
                {
                    more = steps.Peek().MoveNext();
                    if (more) step = steps.Peek().Current;
                }
                catch (Exception e)
                {
                    _wrong.Add(mode + ": " + e.Message.Trim());
                    Debug.Log("[modes] " + mode + ": " + e);
                    yield break;
                }
                if (!more) steps.Pop();
                else if (step is IEnumerator inner) steps.Push(inner);
                else yield return step;
            }
        }

        // ------------------------------------------------------------------ two people in a room

        private MatchRules Rules => _match.HostMatch.Rules;
        private int Them => _friend.Session.LocalPlayerId;

        /// <summary>The line under the score, which stands in the middle whatever it says.</summary>
        private bool Says(string part)
        {
            var line = Named("mp-objective");
            if (!Shown(line) || !Text("mp-objective").Contains(part)) return false;
            Assert.AreEqual(line.panel.visualTree.worldBound.center.x, line.worldBound.center.x, 2f, "not in the middle: \"" + part + "\"");
            return true;
        }

        /// <summary>
        /// The host's phone sounds it, + for good news and - for bad, and nothing else since this was asked before.
        /// Two of a kind within half a second are one, so it takes that long.
        /// </summary>
        private IEnumerator Hears(string news, string what)
        {
            yield return Until(() => _ear.News.Length > 0, 2f, what + ", and nothing is heard");
            yield return Wait(UiCues.NewsCoalesceMs / 1000f);
            Assert.AreEqual(news, _ear.News, what + ", and this is heard");
            _ear.News = "";
        }

        /// <summary>Between the game and its speaker.</summary>
        private sealed class Ear : IUiSound
        {
            public IUiSound Speaker;
            public string News = "";

            public void Play(in UiCue cue, in UiCueContext context)
            {
                if (cue.Id == UiCues.NewsGood) News += "+";
                else if (cue.Id == UiCues.NewsBad) News += "-";
                Speaker.Play(cue, context);
            }
        }

        private bool Scores(string own, string other) => Text("mp-score-own-value") == own && Text("mp-score-other-value") == other;
        private bool FriendIsIn() => _match.Views[Them].Life == LifeState.Alive && !_match.Views[Them].Protected;

        private Vector3 World(V3 shared) => SharedOrigin.ToWorld(new Vector3(shared.X, _match.FloorY, shared.Z));

        /// <summary>A place on the line from our ring (0) to theirs (1), <paramref name="aside"/> metres to its right.</summary>
        private Vector3 Along(float share, float aside = 0f) =>
            Vector3.LerpUnclamped(SharedOrigin.ToWorld(_match.BaseAlpha), SharedOrigin.ToWorld(_match.BaseBravo), share) + Aside(aside);

        private Vector3 Aside(float metres)
        {
            Vector3 line = SharedOrigin.ToWorld(_match.BaseBravo) - SharedOrigin.ToWorld(_match.BaseAlpha);
            line.y = 0f;
            return Vector3.Cross(Vector3.up, line.normalized) * metres;
        }

        private void Look(Vector3 at) => Eye.rotation = Quaternion.LookRotation(at - Eye.position);
        private void Stand(Vector3 feet) => Eye.position = new Vector3(feet.x, Eyes, feet.z);

        private void Put(Vector3 feet)
        {
            _friend.Eye.transform.position = new Vector3(feet.x, Eyes, feet.z);
            _body.position = new Vector3(feet.x, 0f, feet.z) - Flat(_friend.Eye.transform.forward) * 0.3f;
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z).normalized;

        private void Meet(float me, float them)
        {
            Stand(Along(me));
            Put(Along(them));
            Face();
        }

        /// <summary>Each looks at the other.</summary>
        private void Face()
        {
            Vector3 me = Eye.position, them = _friend.Eye.transform.position;
            Look(Chest(them));
            _friend.Eye.transform.rotation = Quaternion.LookRotation(Chest(me) - them);
            Put(them);
        }

        private void Unprotect()
        {
            foreach (var p in _match.HostMatch.Players) p.ProtectedUntil = 0.0;
        }

        /// <summary>The player shoots until the friend goes down, press by press, as not every weapon goes on by itself.</summary>
        private IEnumerator TakeOut()
        {
            var them = _match.HostMatch.Get(Them);
            int before = them.Deaths;
            Face();
            yield return Wait(0.3f);
            for (double end = Time.realtimeSinceStartupAsDouble + 25.0; them.Deaths == before; )
            {
                if (Time.realtimeSinceStartupAsDouble > end) Fail("the friend does not go down");
                Hold(true);
                yield return Wait(0.15f);
                Hold(false);
                yield return Wait(0.05f);
            }
        }

        private IEnumerator GoDown()
        {
            var me = _match.HostMatch.Get(_match.Session.LocalPlayerId);
            int before = me.Deaths;
            Face();
            _friend.Weapon.Refill();
            _friend.Input.FireHeld = true;
            yield return Until(() => me.Deaths > before, 20f, "the friend's shots do nothing");
            _friend.Input.FireHeld = false;
        }
    }
}
