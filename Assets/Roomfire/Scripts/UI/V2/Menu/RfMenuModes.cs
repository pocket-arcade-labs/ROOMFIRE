using Roomfire.Core;

namespace Roomfire.UI.V2
{
    /// <summary>Icon, name and rules line of each match mode, with the numbers read from MatchRules.</summary>
    public static class RfMenuModes
    {
        public static readonly GameModeKind[] All =
        {
            GameModeKind.TeamDeathmatch, GameModeKind.FreeForAll, GameModeKind.Domination, GameModeKind.CaptureTheFlag,
            GameModeKind.KillConfirmed, GameModeKind.SearchAndDestroy, GameModeKind.GunGame,
        };

        public static string Icon(GameModeKind m)
        {
            switch (m)
            {
                case GameModeKind.TeamDeathmatch: return "tdm";
                case GameModeKind.FreeForAll: return "ffa";
                case GameModeKind.Domination: return "dom";
                case GameModeKind.CaptureTheFlag: return "ctf";
                case GameModeKind.KillConfirmed: return "kc";
                case GameModeKind.SearchAndDestroy: return "snd";
                default: return "gun";
            }
        }

        public static string Name(GameModeKind m) => RfStrings.Get("modes." + Key(m) + ".name");
        /// <summary>What the players do, in one or two sentences.</summary>
        public static string About(GameModeKind m) => RfStrings.Get("modes." + Key(m) + ".about");
        /// <summary>What ends it: "First to 30".</summary>
        public static string Goal(GameModeKind m) => RfStrings.Format("modes." + Key(m) + ".goal", MatchRules.For(m).ScoreLimit);

        private static string Key(GameModeKind m)
        {
            switch (m)
            {
                case GameModeKind.TeamDeathmatch: return "tdm";
                case GameModeKind.FreeForAll: return "ffa";
                case GameModeKind.Domination: return "dom";
                case GameModeKind.CaptureTheFlag: return "ctf";
                case GameModeKind.KillConfirmed: return "kc";
                case GameModeKind.SearchAndDestroy: return "snd";
                default: return "gun";
            }
        }
    }
}
