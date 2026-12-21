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
            Assert.That(H(UiCues.QrFound), Is.EqualTo(UiHaptic.Light));
            Assert.That(H(UiCues.ToggleOn), Is.EqualTo(UiHaptic.ToggleOn));
            Assert.That(H(UiCues.ToastIn), Is.EqualTo(UiHaptic.None));
            Assert.That(H(UiCues.ToastWarn), Is.EqualTo(UiHaptic.Warning));
        }

        [Test]
        public void TheMvpStingIsForTheRoomAndTheBuzzOnlyForTheMvp()
        {
            UiCues.TryGet(UiCues.Mvp, out var room);
            UiCues.TryGet(UiCues.MvpSelf, out var self);
            Assert.That(room.Scope, Is.EqualTo(UiCueScope.Room));
            Assert.That(room.Haptic, Is.EqualTo(UiHaptic.None), "every phone in the room plays the sting; none buzz");
            Assert.That(self.Scope, Is.EqualTo(UiCueScope.Personal));
            Assert.That(self.Haptic, Is.EqualTo(UiHaptic.Success));
            Assert.That(self.HasSound, Is.False, "the sting is already playing");
            UiCues.TryGet(UiCues.ToastIn, out var info);
            Assert.That(info.HasSound, Is.False, "info toasts are silent");
        }

        [Test]
        public void ABlockedActionWarnsOnceNotOnEveryTap()
        {
            var g = new UiCueGate();
            UiCues.TryGet(UiCues.Reject, out var reject);
            Assert.That(g.Evaluate(reject, 0, out var h), Is.True);
            Assert.That(h, Is.EqualTo(UiHaptic.Warning));
            for (int t = 200; t < UiCues.RejectCoalesceMs; t += 200)
                Assert.That(g.Evaluate(reject, t, out _), Is.False, "tap at " + t);
            Assert.That(g.Evaluate(reject, UiCues.RejectCoalesceMs + 1, out _), Is.True);
        }

        [Test]
        public void ARejectOnAnotherControlStillAnswers()
        {
            var g = new UiCueGate();
            UiCues.TryGet(UiCues.Reject, out var reject);
            Assert.That(g.Evaluate(reject, 0, "start", out _), Is.True);
            Assert.That(g.Evaluate(reject, 300, "start", out _), Is.False, "the same control, inside 1.5 s");
            Assert.That(g.Evaluate(reject, 400, "lock-teams", out var h), Is.True, "a different control");
            Assert.That(h, Is.EqualTo(UiHaptic.Warning));
        }

        [Test]
        public void TheSelectPitchRunIsBoundedAndDirectional()
        {
            var run = new UiSelectRun();
            Assert.That(run.Next(0, +1), Is.EqualTo(0), "a run starts at the root");
            Assert.That(run.Next(100, +1), Is.EqualTo(1));
            Assert.That(run.Next(200, -1), Is.EqualTo(0), "minus falls");
            Assert.That(run.Next(300, -1), Is.EqualTo(-1));
            int last = 0;
            for (int k = 0; k < 20; k++) last = run.Next(400 + 100 * k, +1);
            Assert.That(last, Is.EqualTo(UiSelectRun.MaxSteps), "a held plus never climbs out of the octave");
            Assert.That(run.Next(400 + 100 * 19 + 700, +1), Is.EqualTo(0), "600 ms of quiet starts a new run");
            Assert.That(UiSelectRun.PitchOf(UiSelectRun.MaxSteps), Is.EqualTo(2f).Within(1e-5), "at most the octave");
            Assert.That(UiSelectRun.PitchOf(-1), Is.EqualTo(System.Math.Pow(2, -3 / 12.0)).Within(1e-5));
            // In key: every step is a degree of the major pentatonic (no tritone, no augmented fifth).
            var degrees = new[] { 0, 2, 4, 7, 9 };
            for (int step = -UiSelectRun.MaxSteps; step <= UiSelectRun.MaxSteps; step++)
            {
                int pc = ((UiSelectRun.SemitonesOf(step) % 12) + 12) % 12;
                Assert.That(degrees, Does.Contain(pc), "step " + step);
            }
        }

        [Test]
        public void AMomentHapticHeldByTheRateLimitIsDeferredNotLost()
        {
            var g = new UiCueGate();
            UiCues.TryGet(UiCues.Select, out var sel);
            UiCues.TryGet(UiCues.Synced, out var synced);
            g.Evaluate(sel, 0, out _);
            g.Evaluate(synced, 20, out var h);
            Assert.That(h, Is.EqualTo(UiHaptic.None));
            Assert.That(g.HasDeferred, Is.True);
            Assert.That(g.TakeDeferred(40), Is.EqualTo(UiHaptic.None), "still inside the 50 ms window");
            Assert.That(g.TakeDeferred(55), Is.EqualTo(UiHaptic.Success));
            Assert.That(g.HasDeferred, Is.False);
            g.Evaluate(sel, 200, out _);
            g.Evaluate(sel, 220, out _);
            Assert.That(g.HasDeferred, Is.False, "a late Selection tick is dropped, not deferred");
            g.NoteWeaponPulse(400);
            g.Evaluate(synced, 405, out _);
            Assert.That(g.TakeDeferred(405 + UiCueGate.DeferMaxMs + 1), Is.EqualTo(UiHaptic.None), "too late: dropped");
        }

        [Test]
        public void CueContextDefaultsToNow()
        {
            var now = UiCueContext.Now;
            Assert.That(now.HasHostTime, Is.False);
            Assert.That(now.Pitch, Is.EqualTo(1f));
            var at = new UiCueContext(12.5, step: 2, pitch: 0f);
            Assert.That(at.HasHostTime, Is.True);
            Assert.That(at.Step, Is.EqualTo(2));
            Assert.That(at.Pitch, Is.EqualTo(1f));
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
        public void CapsCoverEveryLetterANameMayHold()
        {
            // Vietnamese (stacked marks), Romanian comma-below, y with diaeresis: names that the name
            // filter lets through must come out in caps, never mixed case.
            Assert.That(UiText.Caps("Nguyễn"), Is.EqualTo("NGUYỄN"));
            Assert.That(UiText.Caps("Đặng Thị Ấn"), Is.EqualTo("ĐẶNG THỊ ẤN"));
            Assert.That(UiText.Caps("Ionuț Ștefan"), Is.EqualTo("IONUȚ ȘTEFAN"));
            Assert.That(UiText.Caps("ÿvonne"), Is.EqualTo("ŸVONNE"));
            Assert.That(UiText.Caps("straße"), Is.EqualTo("STRAßE"), "no one-character capital: kept");
            for (int c = 0; c <= 0xFFFF; c++)
            {
                char ch = (char)c;
                if (!UiNameCharset.Allowed(ch)) continue;
                char up = char.ToUpperInvariant(ch);
                if (up == ch) continue;
                Assert.That(UiNameCharset.Allowed(up), Is.True, $"U+{c:X4}: its capital U+{(int)up:X4} is drawable too");
                Assert.That(UiText.Caps(ch.ToString()), Is.EqualTo(up.ToString()), $"U+{c:X4} caps to U+{(int)up:X4}");
            }
        }

        [Test]
        public void FirstStrongSetsANamesOwnDirection()
        {
            Assert.That(UiText.FirstStrong("מאיה"), Is.EqualTo(-1));
            Assert.That(UiText.FirstStrong("12 מאיה"), Is.EqualTo(-1), "digits are weak");
            Assert.That(UiText.FirstStrong("NOA."), Is.EqualTo(1));
            Assert.That(UiText.FirstStrong("ĐẶNG"), Is.EqualTo(1));
            Assert.That(UiText.FirstStrong("_-12"), Is.EqualTo(0));
            Assert.That(UiText.FirstStrong(null), Is.EqualTo(0));
        }

        [Test]
        public void FirstStrongSkipsIsolatedNames()
        {
            // P2: an isolated name inside a sentence leaves the sentence its own direction.
            Assert.That(UiText.FirstStrong(UiText.IsolateName("מאיה") + " JOINED"), Is.EqualTo(1));
            Assert.That(UiText.FirstStrong(UiText.IsolateName("NOA") + " הצטרפה"), Is.EqualTo(-1));
            Assert.That(UiText.FirstStrong("\u2066\u2068מאיה\u2069\u2069 6/8"), Is.EqualTo(0), "nested isolates, then weak only");
            Assert.That(UiText.FirstStrong(UiText.IsolateName("מאיה")), Is.EqualTo(0), "all of it isolated: no strong outside");
            Assert.That(UiText.FirstStrong("\u200F12"), Is.EqualTo(-1), "RLM is strong");
            Assert.That(UiText.FirstStrong("\u200E12"), Is.EqualTo(1), "LRM is strong");
            Assert.That(UiText.FirstStrong("مرحبا"), Is.EqualTo(-1), "Arabic is right to left");
            Assert.That(UiText.FirstStrong("6/8"), Is.EqualTo(0), "a count has no direction of its own");
        }

        [Test]
        public void ANameInATitleIsClippedNeverBroken()
        {
            Assert.That(UiText.ClipName("Bartholomews"), Is.EqualTo("BARTHOLOME\u2060\u2026"));
            Assert.That(UiText.ClipName("Noa"), Is.EqualTo("NOA"));
            Assert.That(UiText.ClipName("Nguyễn Thành"), Is.EqualTo("NGUYỄN\u00A0THÀ\u2060\u2026"), "no break between a name's words");
            Assert.That(UiText.ClipName("שמואליקובסקי"), Is.EqualTo("\u2068שמואליקובס\u2060\u2026\u2069"), "the ellipsis inside the isolate");
        }

        [Test]
        public void LicencesReflowIntoParagraphs()
        {
            string src = "Copyright 2016 The Saira Project Authors\n\nThis Font Software is licensed under the SIL Open Font License,\nVersion 1.1.\n\n-----------------------------------------------------------\nSIL OPEN FONT LICENSE\n-----------------------------------------------------------\n\n\n1) Neither the Font Software nor any of its individual components,\nin Original or Modified Versions, may be sold by itself.\n2) Original or Modified Versions of the Font Software may be bundled.";
            var p = UiText.ReflowLicence(src);
            Assert.That(p, Is.EqualTo(new[]
            {
                "Copyright 2016 The Saira Project Authors",
                "This Font Software is licensed under the SIL Open Font License, Version 1.1.",
                "SIL OPEN FONT LICENSE",
                "1) Neither the Font Software nor any of its individual components, in Original or Modified Versions, may be sold by itself.",
                "2) Original or Modified Versions of the Font Software may be bundled.",
            }));
        }

        [Test]
        public void AnIndentedLicenceReflowsAndKeepsItsHeadingsAndItems()
        {
            // the Apache 2.0 text indents every paragraph: the indent alone never starts a line
            string src = "                                 Apache License\n                           Version 2.0, January 2004\n\n" +
                         "      \"Licensor\" shall mean the copyright owner or entity authorized by\n      the copyright owner.\n\n" +
                         "      (a) You must give any other recipients of the Work or\n          Derivative Works a copy of this License; and\n\n" +
                         "          http://www.apache.org/licenses/LICENSE-2.0\n";
            var p = UiText.ReflowLicence(src);
            Assert.That(p, Is.EqualTo(new[]
            {
                "Apache License",
                "Version 2.0, January 2004",
                "\"Licensor\" shall mean the copyright owner or entity authorized by the copyright owner.",
                "(a) You must give any other recipients of the Work or Derivative Works a copy of this License; and",
                "http:/\u2060/\u2060www.apache.org/\u2060licenses/\u2060LICENSE-\u20602.0",
            }));
        }

        [Test]
        public void ALicenceDateNeverBreaks()
        {
            // the licence page had split "26 February / 2007" at LARGEST, right to left as left to right
            var p = UiText.ReflowLicence("SIL OPEN FONT LICENSE Version 1.1 - 26 February 2007\n\nVersion 2.0, January 2004. On 3 May 2010, a year.");
            Assert.That(p, Is.EqualTo(new[]
            {
                "SIL OPEN FONT LICENSE Version 1.1 - 26\u00A0February\u00A02007",
                "Version 2.0, January 2004. On 3\u00A0May\u00A02010, a year.",
            }));
            Assert.That(UiText.ReflowLicence("Section 12 May apply to 2004 copies."), Is.EqualTo(new[] { "Section 12 May apply to 2004 copies." }),
                "a day and a month with no year after them stay apart");
        }

        [Test]
        public void NamesComposeAndKeepTheHebrewGeresh()
        {
            Assert.That(UiText.FilterName("Jose\u0301", out string p1), Is.EqualTo("Jos\u00E9"), "a decomposed accent is composed, not dropped");
            Assert.That(p1, Is.Null);
            Assert.That(UiText.FilterName("\u05D2\u05F3\u05E0\u05D9", out string p2), Is.EqualTo("\u05D2\u05F3\u05E0\u05D9"), "geresh: a Hebrew keyboard's J sound");
            Assert.That(p2, Is.Null);
            Assert.That(UiText.FilterName("\u05D3\u05F4\u05E8", out _), Is.EqualTo("\u05D3\u05F4\u05E8"), "gershayim");
        }

        [Test]
        public void CapsLeavesUnitsAfterNumbersAlone()
        {
            Assert.That(UiText.Caps("Toast · 6 s"), Is.EqualTo("TOAST · 6 s"));
            Assert.That(UiText.Caps("fade 120 ms, then 2s"), Is.EqualTo("FADE 120 ms, THEN 2s"));
            Assert.That(UiText.Caps("largest is 1.4x"), Is.EqualTo("LARGEST IS 1.4x"));
            Assert.That(UiText.Caps("-18 dB under the gun"), Is.EqualTo("-18 dB UNDER THE GUN"));
            Assert.That(UiText.Caps("6 sets"), Is.EqualTo("6 SETS"), "a word that starts like a unit is a word");
            Assert.That(UiText.Caps("s 6 s"), Is.EqualTo("S 6 s"));
        }

        [Test]
        public void NamesAreCapsAndHebrewNamesAreIsolated()
        {
            Assert.That(UiText.Name(" noa "), Is.EqualTo("NOA"));
            Assert.That(UiText.Name("מאיה"), Is.EqualTo("\u2068מאיה\u2069"));
            Assert.That(UiText.Name(null), Is.Null);
        }

        [Test]
        public void NameProblemsAreCaughtBeforeTheRoomSeesThem()
        {
            Assert.That(UiText.NameProblem("Noa"), Is.Null);
            Assert.That(UiText.NameProblem("מאיה"), Is.Null);
            Assert.That(UiText.NameProblem("D.J. Itai"), Is.Null);
            Assert.That(UiText.NameProblem("   "), Is.EqualTo("Empty"));
            Assert.That(UiText.NameProblem("..."), Is.EqualTo("Empty"));
            Assert.That(UiText.NameProblem("ABCDEFGHIJKLM"), Is.EqualTo("TooLong"));
            Assert.That(UiText.NameProblem("NOA\u202E"), Is.EqualTo("Controls"));
            Assert.That(UiText.NameProblem("A\u200BB"), Is.EqualTo("Controls"));
            Assert.That(UiText.NameProblem("Иван"), Is.EqualTo("Script"));
            Assert.That(UiText.NameProblem("NOA\uD83D\uDE00"), Is.EqualTo("Symbol"), "emoji");
        }

        [Test]
        public void TheNameCharsetIsWhatTheFontsDraw()
        {
            Assert.That(UiText.NameProblem("Trần Vũ"), Is.Null, "Vietnamese: Saira draws it");
            Assert.That(UiText.NameProblem("Zoë-Ann"), Is.Null);
            Assert.That(UiText.NameProblem("O'Neil_2"), Is.Null);
            Assert.That(UiText.NameProblem("\u0243ob"), Is.EqualTo("Script"), "Latin Extended-B letters Saira lacks");
            Assert.That(UiText.NameProblem("\uFB2Aלום"), Is.EqualTo("Script"), "Hebrew presentation forms Rubik lacks");
            Assert.That(UiText.NameProblem("NOA\u2665"), Is.EqualTo("Symbol"));
            Assert.That(UiText.NameProblem("NOA!"), Is.EqualTo("Symbol"));
            Assert.That(UiText.NameProblemKey("Script"), Is.EqualTo("name.problem.script"));
            Assert.That(UiText.NameProblemKey(null), Is.Null);
            for (char c = 'a'; c <= 'z'; c++) Assert.That(UiNameCharset.Allowed(c), Is.True);
            for (char c = '\u05D0'; c <= '\u05EA'; c++) Assert.That(UiNameCharset.Allowed(c), Is.True);
            Assert.That(UiNameCharset.Allowed('\u0416'), Is.False);
        }

        [Test]
        public void TypingDropsWhatCantBeDrawnAndSaysWhy()
        {
            Assert.That(UiText.FilterName("NoaИ", out var why), Is.EqualTo("Noa"));
            Assert.That(why, Is.EqualTo("Script"));
            Assert.That(UiText.FilterName("No\uD83D\uDE00a", out why), Is.EqualTo("Noa"));
            Assert.That(why, Is.EqualTo("Symbol"));
            Assert.That(UiText.FilterName("Konstantinoss", out why), Is.EqualTo("Konstantinos"));
            Assert.That(why, Is.EqualTo("TooLong"));
            Assert.That(UiText.FilterName("מאיה", out why), Is.EqualTo("מאיה"));
            Assert.That(why, Is.Null);
            Assert.That(UiText.CleanName("  NOA\u202E\u2665 "), Is.EqualTo("NOA"), "a received name is made safe to draw");
            Assert.That(UiText.CleanName(null), Is.Null);
            Assert.That(UiText.NameAlone(" noa\u2665 "), Is.EqualTo("NOA"));
            Assert.That(UiText.NameAlone("מאיה"), Is.EqualTo("מאיה"), "alone in its label: no isolates");
        }

        [Test]
        public void PluralsFollowCldrPerLanguage()
        {
            Assert.That(UiPlural.Category("en", 1), Is.EqualTo("one"));
            Assert.That(UiPlural.Category("en", 2), Is.EqualTo("other"));
            Assert.That(UiPlural.Category("en", 0), Is.EqualTo("other"));
            Assert.That(UiPlural.Category("he", 2), Is.EqualTo("two"));
            Assert.That(UiPlural.Category("he", 20), Is.EqualTo("other"));
            var en = UiStringTable.Parse("en", "seat.more.one = {0} more needs to sync\nseat.more.other = {0} more need to sync\n");
            Assert.That(en.Plural("seat.more", 1), Is.EqualTo("1 more needs to sync"));
            Assert.That(en.Plural("seat.more", 3), Is.EqualTo("3 more need to sync"));
            var he = UiStringTable.Parse("he", "", en);
            Assert.That(he.Plural("seat.more", 2), Is.EqualTo("2 more need to sync"), "falls back to other");
            var toast = UiStringTable.Parse("en", "toast.joined.more.other = {1} and {0} others joined\n");
            Assert.That(toast.Plural("toast.joined.more", 2, "Dana"), Is.EqualTo("Dana and 2 others joined"));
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
