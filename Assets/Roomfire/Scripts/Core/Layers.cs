namespace Roomfire
{
    /// <summary>
    /// Fixed layer indices. Named in TagManager by ROOMFIRE ▸ Setup Project; the code only
    /// relies on the indices, so an unnamed layer still works.
    /// </summary>
    public static class Layers
    {
        /// <summary>First-person hands and weapon, drawn by the overlay camera.</summary>
        public const int ViewModel = 30;
        /// <summary>Remote player hit capsules. Never rendered.</summary>
        public const int PlayerHitbox = 29;
        /// <summary>PvE enemies.</summary>
        public const int Enemy = 28;
        /// <summary>AR planes and other room geometry used for decals and shadows.</summary>
        public const int Room = 27;
        /// <summary>Pieces of a destroyed drone. They fall on the room and touch nothing else.</summary>
        public const int Debris = 26;
        /// <summary>The unseen floor under the pieces: only they touch it.</summary>
        public const int DebrisFloor = 25;

        public const int ViewModelMask = 1 << ViewModel;
        public const int PlayerMask = 1 << PlayerHitbox;
        public const int HitscanMask = PlayerMask | (1 << Enemy) | (1 << Room);
    }
}
