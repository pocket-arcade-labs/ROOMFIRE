using UnityEngine;

namespace Roomfire.Multiplayer
{
    /// <summary>
    /// On-device check that a human body (shape only, never a face) is under the crosshair
    /// (spec §5.3.2). Platform providers plug in here; with none, shots are capsule-only and the
    /// host applies the tighter capsule. Nothing from the camera image leaves the device.
    /// </summary>
    public interface IBodyCheck
    {
        bool Available { get; }
        /// <summary>True if a body covers <paramref name="viewportPoint"/> (0..1, origin bottom-left) in the current frame.</summary>
        bool BodyAt(Vector2 viewportPoint);
    }

    public static class BodyCheck
    {
        private sealed class None : IBodyCheck
        {
            public bool Available => false;
            public bool BodyAt(Vector2 viewportPoint) => false;
        }

        /// <summary>For a phone that cannot tell, which leaves a hit to the capsule.</summary>
        public static readonly IBodyCheck Nothing = new None();

        public static IBodyCheck Current { get; set; } = Nothing;
    }
}
