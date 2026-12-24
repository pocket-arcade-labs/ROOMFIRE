using Roomfire.Core;

namespace Roomfire.UI
{
    /// <summary>
    /// What a player can do about a phone that does not find the room, or has lost it (DECISIONS 190). An iPhone does not tell
    /// a dark room from an empty wall, so the words for the wall name the light as well.
    /// </summary>
    public static class RoomWords
    {
        public const string TooDark = "Too dark for the camera. Turn on a light.";
        private const string NoCamera = "Another app is using the camera. Close it.";

        public static string Of(ScanStep step)
        {
            switch (step)
            {
                case ScanStep.Floor: return "Point the camera at the floor and move the phone slowly from side to side. Keep walking space clear.";
                case ScanStep.Walls: return "Now point it slowly at two walls. A corner, a door or a picture is found faster than a plain wall.";
                case ScanStep.Dark: return TooDark;
                case ScanStep.Fast: return "Too fast. Move the phone slowly.";
                case ScanStep.Plain: return "Too little to see here. Turn on a light, or point the camera at furniture or a corner.";
                default: return NoCamera;
            }
        }

        /// <summary>For a note during play, which is one short line.</summary>
        public static string Lost(RoomTrouble why) =>
            why == RoomTrouble.Dark ? TooDark : why == RoomTrouble.NoCamera ? NoCamera : "Lost the room. Look around slowly.";
    }
}
