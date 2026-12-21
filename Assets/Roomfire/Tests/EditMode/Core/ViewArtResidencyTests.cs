using System.Collections.Generic;
using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    /// <summary>Which weapons' view-model art stays loaded (DECISIONS 119): pinned default, equipped, one preload.</summary>
    public class ViewArtResidencyTests
    {
        private const int Wasp = WeaponCatalog.WaspSidearm, Halden = WeaponCatalog.HaldenSmg, Corvin = WeaponCatalog.CorvinRifle,
                          Bastion = WeaponCatalog.BastionShotgun, Tallow = WeaponCatalog.TallowMarksman, Morrow = WeaponCatalog.MorrowLmg;

        private static List<int> Released(ViewArtResidency r, params int[] resident)
        {
            var list = new List<int>();
            r.Release(resident, list);
            return list;
        }

        private static int Kept(ViewArtResidency r)
        {
            int n = 0;
            for (int id = Wasp; id <= Morrow; id++) if (r.Keeps(id)) n++;
            return n;
        }

        [Test]
        public void AtBootOnlyTheDefaultIsKept()
        {
            var r = new ViewArtResidency(Corvin);
            Assert.That(r.Equipped, Is.EqualTo(Corvin));
            Assert.That(r.Next, Is.EqualTo(0));
            Assert.That(Kept(r), Is.EqualTo(1));
            Assert.That(Released(r, Corvin, Wasp), Is.EqualTo(new[] { Wasp }));
        }

        [Test]
        public void ALobbyPickIsPreloadedAndTheLastPickWins()
        {
            var r = new ViewArtResidency(Corvin);
            Assert.That(r.Preload(Halden), Is.True);
            Assert.That(r.Keeps(Halden), Is.True);
            Assert.That(r.Preload(Halden), Is.False, "same pick: nothing changes");
            Assert.That(r.Preload(Bastion), Is.True);
            Assert.That(r.Keeps(Halden), Is.False, "the earlier pick is released");
            Assert.That(Released(r, Corvin, Halden, Bastion), Is.EqualTo(new[] { Halden }));
        }

        [Test]
        public void PickingThePinnedOrEquippedWeaponNeedsNoPreload()
        {
            var r = new ViewArtResidency(Corvin);
            r.Preload(Tallow);
            Assert.That(r.Preload(Corvin), Is.True);
            Assert.That(r.Next, Is.EqualTo(0));
            r.Equip(Morrow);
            Assert.That(r.Preload(Morrow), Is.False);
            Assert.That(r.Next, Is.EqualTo(0));
        }

        [Test]
        public void EquippingThePreloadMovesItAndReleasesTheOldWeapon()
        {
            var r = new ViewArtResidency(Corvin);
            r.Equip(Halden);
            r.Preload(Wasp);
            r.Equip(Wasp);
            Assert.That(r.Equipped, Is.EqualTo(Wasp));
            Assert.That(r.Next, Is.EqualTo(0));
            Assert.That(Released(r, Corvin, Halden, Wasp), Is.EqualTo(new[] { Halden }));
        }

        [Test]
        public void NeverMoreThanThreeAndTheDefaultNeverLeaves()
        {
            var r = new ViewArtResidency(Corvin);
            int[] seq = { Wasp, Halden, Bastion, Tallow, Morrow, Wasp, Corvin, Morrow, Halden };
            foreach (var id in seq)
            {
                r.Preload(id);
                Assert.That(Kept(r), Is.LessThanOrEqualTo(ViewArtResidency.MaxResident));
                r.Equip(id);
                Assert.That(Kept(r), Is.LessThanOrEqualTo(ViewArtResidency.MaxResident));
                Assert.That(r.Keeps(Corvin), Is.True);
            }
            r.Equip(Corvin);   // match over: back to the default, nothing left but it
            Assert.That(Kept(r), Is.EqualTo(1));
        }

        [Test]
        public void NoneIsNeverKept()
        {
            var r = new ViewArtResidency(Corvin);
            Assert.That(r.Keeps(0), Is.False);
            Assert.That(Released(r, 0), Is.EqualTo(new[] { 0 }));
        }
    }
}
