using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    public class UiFeedbackRulesTests
    {
        [Test]
        public void EveryCueIdIsUniqueAndLookedUp()
        {
            int n = 0;
            foreach (var cue in UiCues.All)
            {
                Assert.That(UiCues.TryGet(cue.Id, out var back), Is.True);
                Assert.That(back.Id, Is.EqualTo(cue.Id));
                n++;
            }
            Assert.That(n, Is.GreaterThan(20));
            Assert.That(UiCues.TryGet("no.such.cue", out _), Is.False);
            Assert.That(UiCues.TryGet(null, out _), Is.False);
        }

        [Test]
        public void HapticMappingFollowsTheSpec()
        {
            UiHaptic H(string id) { UiCues.TryGet(id, out var c); return c.Haptic; }
            Assert.That(H(UiCues.PressPrimary), Is.EqualTo(UiHaptic.Light));
            Assert.That(H(UiCues.Press), Is.EqualTo(UiHaptic.None));
            Assert.That(H(UiCues.Select), Is.EqualTo(UiHaptic.Selection));
            Assert.That(H(UiCues.Synced), Is.EqualTo(UiHaptic.Success));
            Assert.That(H(UiCues.LevelUp), Is.EqualTo(UiHaptic.Success));
            Assert.That(H(UiCues.Reject), Is.EqualTo(UiHaptic.Warning));
            Assert.That(H(UiCues.Error), Is.EqualTo(UiHaptic.Warning));
            Assert.That(H(UiCues.XpCount), Is.EqualTo(UiHaptic.None), "XP count-up has no haptics");
        }

        [Test]
        public void HapticsAreRateLimitedTo50Ms()
        {
            var g = new UiCueGate();
            UiCues.TryGet(UiCues.Select, out var sel);
            Assert.That(g.Evaluate(sel, 0, out var h0), Is.True);
            Assert.That(h0, Is.EqualTo(UiHaptic.Selection));
            Assert.That(g.Evaluate(sel, 30, out var h1), Is.True, "the sound still plays");
            Assert.That(h1, Is.EqualTo(UiHaptic.None));
            g.Evaluate(sel, 60, out var h2);
            Assert.That(h2, Is.EqualTo(UiHaptic.Selection));
        }

        [Test]
        public void UiHapticsYieldToWeaponPulses()
        {
            var g = new UiCueGate();
            UiCues.TryGet(UiCues.PressPrimary, out var press);
            g.NoteWeaponPulse(100);
            g.Evaluate(press, 120, out var h);
            Assert.That(h, Is.EqualTo(UiHaptic.None));
            g.Evaluate(press, 131, out h);
            Assert.That(h, Is.EqualTo(UiHaptic.Light));
        }

        [Test]
        public void VibrationOffSilencesHapticsNotSounds()
        {
            var g = new UiCueGate { Vibration = UiVibration.Off };
            UiCues.TryGet(UiCues.Synced, out var synced);
            Assert.That(g.Evaluate(synced, 0, out var h), Is.True);
            Assert.That(h, Is.EqualTo(UiHaptic.None));
        }

        [Test]
        public void SyncSamplesBuzzEveryFourth()
        {
            var g = new UiCueGate();
            UiCues.TryGet(UiCues.SyncSample, out var s);
            var got = new System.Collections.Generic.List<int>();
            for (int i = 0; i < 12; i++)
            {
                g.Evaluate(s, i * 100, out var h);
                if (h != UiHaptic.None) got.Add(i + 1);
            }
            Assert.That(got, Is.EqualTo(new[] { 1, 5, 9 }));
            g.ResetRepeats(UiCues.SyncSample);
            g.Evaluate(s, 5000, out var again);
            Assert.That(again, Is.EqualTo(UiHaptic.Selection));
        }

        [Test]
        public void HostEventCuesCoalesceWithin600Ms()
        {
            var g = new UiCueGate();
            UiCues.TryGet(UiCues.LobbyJoin, out var join);
            Assert.That(join.Scope, Is.EqualTo(UiCueScope.Host));
            Assert.That(g.Evaluate(join, 0, out _), Is.True);
            Assert.That(g.Evaluate(join, 400, out _), Is.False);
            Assert.That(g.Evaluate(join, 650, out _), Is.True);
        }

        [Test]
        public void TextSizeStepsAndOsMapping()
        {
            Assert.That(UiText.Scale(UiTextSize.Default), Is.EqualTo(1f));
            Assert.That(UiText.Scale(UiTextSize.Large), Is.EqualTo(1.2f));
            Assert.That(UiText.Scale(UiTextSize.Largest), Is.EqualTo(1.4f));
            Assert.That(UiText.FromAndroidFontScale(1.0f), Is.EqualTo(UiTextSize.Default));
            Assert.That(UiText.FromAndroidFontScale(1.15f), Is.EqualTo(UiTextSize.Large));
            Assert.That(UiText.FromAndroidFontScale(1.3f), Is.EqualTo(UiTextSize.Large));
            Assert.That(UiText.FromAndroidFontScale(2.0f), Is.EqualTo(UiTextSize.Largest));
            Assert.That(UiText.FromIosContentSize("UICTContentSizeCategoryL"), Is.EqualTo(UiTextSize.Default));
            Assert.That(UiText.FromIosContentSize("UICTContentSizeCategoryXL"), Is.EqualTo(UiTextSize.Large));
            Assert.That(UiText.FromIosContentSize("UICTContentSizeCategoryXXXL"), Is.EqualTo(UiTextSize.Largest));
            Assert.That(UiText.FromIosContentSize("UICTContentSizeCategoryAccessibilityM"), Is.EqualTo(UiTextSize.Largest));
            Assert.That(UiText.FromIosContentSize(null), Is.EqualTo(UiTextSize.Default));
        }

        [Test]
        public void CapsTouchLatinOnly()
        {
            Assert.That(UiText.Caps("Noa's room"), Is.EqualTo("NOA'S ROOM"));
            Assert.That(UiText.Caps("café · größe"), Is.EqualTo("CAFÉ · GRÖßE"));
            Assert.That(UiText.Caps("מאיה joined"), Is.EqualTo("מאיה JOINED"));
            Assert.That(UiText.Caps("ALREADY"), Is.SameAs("ALREADY").Or.EqualTo("ALREADY"));
            Assert.That(UiText.Caps(""), Is.EqualTo(""));
            Assert.That(UiText.Caps(null), Is.Null);
        }

        [Test]
        public void NamesAreIsolatedAndRtlIsDetected()
        {
            Assert.That(UiText.IsolateName("מאיה"), Is.EqualTo("\u2068מאיה\u2069"));
            Assert.That(UiText.HasRtl("מאיה"), Is.True);
            Assert.That(UiText.HasRtl("DANA"), Is.False);
        }

        [Test]
        public void StepperStaysInLimitsAndEditsTurnAutoOff()
        {
            var s = new UiValueStepper(1, 10, 1, 3, auto: true, autoValue: 3);
            Assert.That(s.Auto, Is.True);
            s.SetAutoValue(4);
            Assert.That(s.Value, Is.EqualTo(4));
            Assert.That(s.Increment(), Is.True);
            Assert.That(s.Auto, Is.False, "editing turns AUTO off");
            Assert.That(s.Value, Is.EqualTo(5));
            s.SetAutoValue(7);
            Assert.That(s.Value, Is.EqualTo(5), "AUTO off: the player count no longer moves it");
            s.SetAuto(true);
            Assert.That(s.Value, Is.EqualTo(7));
            s.Set(99, byPlayer: true);
            Assert.That(s.Value, Is.EqualTo(10));
            Assert.That(s.CanIncrement, Is.False);
            Assert.That(s.Increment(), Is.False);
            s.Set(-5, byPlayer: true);
            Assert.That(s.CanDecrement, Is.False);
        }

        [Test]
        public void LongPressRepeats()
        {
            Assert.That(UiValueStepper.RepeatSteps(0), Is.EqualTo(1));
            Assert.That(UiValueStepper.RepeatSteps(449), Is.EqualTo(1));
            Assert.That(UiValueStepper.RepeatSteps(450), Is.EqualTo(2));
            Assert.That(UiValueStepper.RepeatSteps(450 + 110 * 3), Is.EqualTo(5));
        }
    }
}
