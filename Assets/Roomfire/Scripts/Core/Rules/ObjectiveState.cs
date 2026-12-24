using System.Collections.Generic;

namespace Roomfire.Core
{
    /// <summary>One dropped Kill Confirmed tag as clients see it.</summary>
    public struct TagView
    {
        public int Id;
        public Team VictimTeam;
        public V3 Pos;
    }

    /// <summary>
    /// What clients need to draw objectives, captured from the host's tracker and match and sent
    /// as <see cref="NetMsg.Objective"/> at 10 Hz. Engine-free; reused, no allocation after warm-up.
    /// Layout (zones, sites, bases) is not sent: every device derives it from the two bases.
    /// </summary>
    public sealed class ObjectiveState
    {
        public const int MaxTags = 24;

        public GameModeKind Mode;
        // Domination
        public readonly Team[] ZoneOwner = new Team[3];
        public readonly Team[] ZoneClaimant = new Team[3];
        public readonly float[] ZoneProgress = new float[3];
        // CTF, indexed by team (1, 2)
        public readonly FlagState[] Flag = new FlagState[3];
        public readonly int[] FlagCarrier = { -1, -1, -1 };
        public readonly V3[] FlagPos = new V3[3];
        // Kill Confirmed
        public readonly List<TagView> Tags = new List<TagView>(MaxTags);
        // S&D
        public int Round;
        public Team Attacking = Team.Alpha;
        public bool Planted;
        public int PlantSite = -1;
        public float PlantProgress, DefuseProgress;
        /// <summary>Seconds left in the round, on the bomb fuse once planted, or until the next round comes at the latest.</summary>
        public float RoundSecondsLeft;
        /// <summary>GO of the round on the host clock; still ahead while it counts down.</summary>
        public double RoundStart;

        public static bool IsObjectiveMode(GameModeKind m) =>
            m == GameModeKind.Domination || m == GameModeKind.CaptureTheFlag ||
            m == GameModeKind.KillConfirmed || m == GameModeKind.SearchAndDestroy;

        /// <summary>Host: copies the live state.</summary>
        public void Capture(Match match, ObjectiveTracker tracker, double now)
        {
            Mode = match.Rules.Mode;
            for (int z = 0; z < 3; z++)
            {
                ZoneOwner[z] = match.ZoneOwner(z);
                ZoneClaimant[z] = tracker.ZoneClaimant[z];
                ZoneProgress[z] = tracker.ZoneProgress[z];
            }
            for (int t = 1; t <= 2; t++)
            {
                Flag[t] = tracker.Flag[t];
                FlagCarrier[t] = tracker.FlagCarrier[t];
                FlagPos[t] = tracker.FlagPos[t];
            }
            Tags.Clear();
            var tags = match.Tags;
            for (int i = 0; i < tags.Count && Tags.Count < MaxTags; i++)
            {
                if (!tracker.TagPos.TryGetValue(tags[i].Id, out var pos)) continue;
                Tags.Add(new TagView { Id = tags[i].Id, VictimTeam = tags[i].VictimTeam, Pos = pos });
            }
            Round = match.Round;
            Attacking = match.AttackingTeam;
            Planted = match.BombPlanted;
            PlantSite = tracker.PlantSite;
            PlantProgress = tracker.PlantProgress;
            DefuseProgress = tracker.DefuseProgress;
            RoundStart = match.RoundStartTime;
            double left = Planted ? match.BombDetonateTime - now
                : match.Phase == MatchPhase.RoundOver ? match.RoundEndTime + Match.RoundWaitSeconds - now
                : match.Rules.RoundTimeSeconds - System.Math.Max(0.0, now - match.RoundStartTime); // a full clock through the countdown
            RoundSecondsLeft = (float)System.Math.Max(0.0, left);
        }

        public void Write(ref ByteWriter w)
        {
            w.U8((byte)Mode);
            switch (Mode)
            {
                case GameModeKind.Domination:
                    for (int z = 0; z < 3; z++) { w.U8((byte)ZoneOwner[z]); w.U8((byte)ZoneClaimant[z]); w.U8(Unit(ZoneProgress[z])); }
                    break;
                case GameModeKind.CaptureTheFlag:
                    for (int t = 1; t <= 2; t++) { w.U8((byte)Flag[t]); w.U8(Id(FlagCarrier[t])); w.Vec(FlagPos[t]); }
                    break;
                case GameModeKind.KillConfirmed:
                    w.U8((byte)Tags.Count);
                    for (int i = 0; i < Tags.Count; i++) { w.U16((ushort)Tags[i].Id); w.U8((byte)Tags[i].VictimTeam); w.Vec(Tags[i].Pos); }
                    break;
                case GameModeKind.SearchAndDestroy:
                    w.U8((byte)Round); w.U8((byte)Attacking); w.Bool(Planted); w.U8(Id(PlantSite));
                    w.U8(Unit(PlantProgress)); w.U8(Unit(DefuseProgress)); w.F32(RoundSecondsLeft); w.F64(RoundStart);
                    break;
            }
        }

        public void Read(ref ByteReader r)
        {
            Mode = (GameModeKind)r.U8();
            switch (Mode)
            {
                case GameModeKind.Domination:
                    for (int z = 0; z < 3; z++) { ZoneOwner[z] = (Team)r.U8(); ZoneClaimant[z] = (Team)r.U8(); ZoneProgress[z] = r.U8() / 255f; }
                    break;
                case GameModeKind.CaptureTheFlag:
                    for (int t = 1; t <= 2; t++) { Flag[t] = (FlagState)r.U8(); FlagCarrier[t] = FromId(r.U8()); FlagPos[t] = r.Vec(); }
                    break;
                case GameModeKind.KillConfirmed:
                    Tags.Clear();
                    int n = r.U8();
                    for (int i = 0; i < n; i++)
                    {
                        var t = new TagView { Id = r.U16(), VictimTeam = (Team)r.U8(), Pos = r.Vec() };
                        if (Tags.Count < MaxTags) Tags.Add(t);
                    }
                    break;
                case GameModeKind.SearchAndDestroy:
                    Round = r.U8(); Attacking = (Team)r.U8(); Planted = r.Bool(); PlantSite = FromId(r.U8());
                    PlantProgress = r.U8() / 255f; DefuseProgress = r.U8() / 255f; RoundSecondsLeft = r.F32(); RoundStart = r.F64();
                    break;
            }
        }

        private static byte Unit(float v) => (byte)(v <= 0f ? 0 : v >= 1f ? 255 : (int)(v * 255f + 0.5f));
        private static byte Id(int id) => id < 0 ? (byte)255 : (byte)id;
        private static int FromId(byte b) => b == 255 ? -1 : b;
    }
}
