namespace Roomfire.Core
{
    /// <summary>Team a player belongs to. FFA and Gun Game use <see cref="None"/>.</summary>
    public enum Team : byte
    {
        None = 0,
        Alpha = 1,
        Bravo = 2,
    }

    public enum GameModeKind : byte
    {
        TeamDeathmatch = 0,
        FreeForAll = 1,
        Domination = 2,
        CaptureTheFlag = 3,
        KillConfirmed = 4,
        SearchAndDestroy = 5,
        GunGame = 6,
    }

    public enum WeaponClass : byte
    {
        Sidearm = 0,
        Smg = 1,
        AssaultRifle = 2,
        Shotgun = 3,
        Marksman = 4,
        Lmg = 5,
    }

    public enum FireMode : byte
    {
        Semi = 0,
        Auto = 1,
        Pump = 2,
    }

    public enum Killstreak : byte
    {
        None = 0,
        RoomScan = 1,
        Overcharge = 2,
        SentryDrop = 3,
    }

    /// <summary>Why the host rejected a shot claim. <see cref="Accepted"/> means it was applied.</summary>
    public enum ShotVerdict : byte
    {
        Accepted = 0,
        UnknownPlayer = 1,
        ShooterDead = 2,
        TargetDead = 3,
        TargetProtected = 4,
        FriendlyFire = 5,
        FireRateExceeded = 6,
        OutOfAmmo = 7,
        OutOfRange = 8,
        MatchNotRunning = 9,
        SelfHit = 10,
        NotConfirmed = 11,
        WrongWeapon = 12,
    }

    public enum MatchPhase : byte
    {
        Lobby = 0,
        Running = 1,
        RoundOver = 2,
        Ended = 3,
    }

    public enum LifeState : byte
    {
        Alive = 0,
        /// <summary>Kill-cam is playing. Cannot respawn yet.</summary>
        KillCam = 1,
        /// <summary>Walking back to base; can respawn by holding inside it.</summary>
        WalkingBack = 2,
        /// <summary>No-respawn mode: watching until the round ends.</summary>
        Spectating = 3,
    }
}
