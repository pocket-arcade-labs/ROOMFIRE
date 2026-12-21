using System.Collections.Generic;

namespace Roomfire.Core
{
    /// <summary>
    /// Which weapons' view-model art (model, material, 4K maps) stays loaded (DECISIONS 118). Before it,
    /// GameConfig held every weapon's prefab, so loading the config from Resources loaded all six weapons'
    /// maps: 190 MiB at ASTC 6x6, 252 MiB with 4x4 normals. Now the art loads when a weapon is equipped and
    /// at most three weapons' art is resident (40 to 150 MiB):
    ///   the pinned weapon (the default: home, PvE and the end of every match equip it, so going back to
    ///   it never waits on a load), the equipped one, and the next one (the loadout picked in the lobby
    ///   or while dead, loaded in the background so its equip does not hitch).
    /// Ids are WeaponCatalog ids; 0 is none. Engine-free: Roomfire.Weapons.ViewModelArt does the loading
    /// and asks this which ids to release. Allocates nothing after construction.
    /// </summary>
    public sealed class ViewArtResidency
    {
        public const int MaxResident = 3;

        public int Pinned { get; }
        public int Equipped { get; private set; }
        public int Next { get; private set; }

        public ViewArtResidency(int pinned)
        {
            Pinned = pinned;
            Equipped = pinned;
        }

        /// <summary><paramref name="id"/> is equipped: it is kept, and stops being the preload.</summary>
        public void Equip(int id)
        {
            Equipped = id;
            if (Next == id) Next = 0;
        }

        /// <summary>
        /// <paramref name="id"/> is likely equipped next: keep it loaded. One preload at a time, so the
        /// last pick wins; an id already pinned or equipped needs none. True when the preload changed.
        /// </summary>
        public bool Preload(int id)
        {
            int next = id == Pinned || id == Equipped ? 0 : id;
            if (next == Next) return false;
            Next = next;
            return true;
        }

        public bool Keeps(int id) => id > 0 && (id == Pinned || id == Equipped || id == Next);

        /// <summary>Adds to <paramref name="release"/> each of <paramref name="resident"/> this rule no longer keeps; returns how many.</summary>
        public int Release(IReadOnlyList<int> resident, List<int> release)
        {
            int n = 0;
            for (int i = 0; i < resident.Count; i++)
            {
                if (Keeps(resident[i])) continue;
                release.Add(resident[i]);
                n++;
            }
            return n;
        }
    }
}
