using NUnit.Framework;
using Roomfire.Core;

namespace Roomfire.Tests
{
    /// <summary>UiText.Keep: where copy may break (spec 2.1). "_" in the expected strings is a no-break space.</summary>
    public class UiTextKeepTests
    {
        private static string K(string s) => UiText.Keep(s).Replace('\u00A0', '_');

        [Test]
        public void TheMiddleDotGoesWithTheWordAfterIt()
        {
            // a wrapped line may start with the dot, never end on it
            Assert.That(K("TEAM DEATHMATCH · 4:12 LEFT"), Is.EqualTo("TEAM DEATHMATCH ·_4:12_LEFT"));
            Assert.That(K("You are hosting · room K7Q 2PX"), Is.EqualTo("You are hosting ·_room K7Q_2PX"));
        }

        [Test]
        public void ALeaningWordStaysWithTheNextOne()
        {
            Assert.That(K("Effects lowered. Take a break soon."), Is.EqualTo("Effects lowered. Take a_break_soon."));
            Assert.That(K("DEV PLACEHOLDER RENDERS, NOT FINAL ART"), Is.EqualTo("DEV PLACEHOLDER RENDERS, NOT_FINAL_ART"));
            Assert.That(K("Mode · a guest's view"), Is.EqualTo("Mode ·_a_guest's_view"));
            Assert.That(K("No clips"), Is.EqualTo("No clips"), "two words: nothing leans");
        }

        [Test]
        public void ANameInCapitalsInSentenceCopyIsOneUnit()
        {
            Assert.That(K("Open FACE BLUR in Settings to hide it."), Is.EqualTo("Open FACE_BLUR in Settings to hide_it."));
            Assert.That(K("Turn on RECORD YOUR VIEW, then play a match."), Is.EqualTo("Turn on RECORD YOUR VIEW, then play a_match."),
                        "16 characters: one unit would outgrow a card's line at LARGEST and be cut inside a word");
            Assert.That(K("TURN ON RECORD YOUR VIEW"), Is.EqualTo("TURN ON RECORD YOUR_VIEW"), "all capitals: a label, not a name in copy");
        }

        [Test]
        public void ANumberKeepsTheWordAfterIt()
        {
            Assert.That(K("Needs 4 players"), Is.EqualTo("Needs 4_players"));
            Assert.That(K("4.2 m apart"), Is.EqualTo("4.2_m apart"), "joining the last two would leave no place to break");
            Assert.That(K("First to 30"), Is.EqualTo("First to_30"));
            Assert.That(K("Building 64%"), Is.EqualTo("Building 64%"));
        }

        [Test]
        public void TheLastTwoShortWordsOfAParagraphStayTogether()
        {
            Assert.That(K("CAPTURE THE FLAG"), Is.EqualTo("CAPTURE THE_FLAG"));
            Assert.That(K("Yours must be home to score."), Is.EqualTo("Yours must be home to_score."));
            Assert.That(K("Collect tags"), Is.EqualTo("Collect tags"), "two words: nothing to keep");
            Assert.That(K("one two extraordinarily-long-words"), Is.EqualTo("one two extraordinarily-long-words"), "more than 11 letters together");
            Assert.That(K("NO LOCAL NETWORK"), Is.EqualTo("NO_LOCAL NETWORK"), "12 letters: joined they outgrow a card's line at LARGEST");
            Assert.That(K("No clips yet"), Is.EqualTo("No_clips yet"), "never the paragraph's last place to break");
            Assert.That(K("First line here.\nSecond line here."), Is.EqualTo("First line_here.\nSecond line_here."));
        }

        [Test]
        public void TheLastTwoWordsCountLettersNotPunctuation()
        {
            // "synced phone." holds 11 letters; counted with its period (12) it was left apart, and "phone." stood
            // alone on the errors banner's last line at LARGE and LARGEST
            Assert.That(K("Shots may miss. Aim at any synced phone."), Is.EqualTo("Shots may miss. Aim at any synced_phone."));
            Assert.That(K("Keep going, champion."), Is.EqualTo("Keep going, champion."), "13 letters: apart");
            Assert.That(K("one two three, four!"), Is.EqualTo("one two three,_four!"), "9 letters, two marks");
        }

        [Test]
        public void TagsAndIsolatesAreSkipped()
        {
            Assert.That(K("First team to <b>30</b> downs · <b>6:00</b> cap"), Is.EqualTo("First team to <b>30</b>_downs ·_<b>6:00</b>_cap"));
            Assert.That(K("\u2068מאיה\u2069'S PHONE LEFT"), Is.EqualTo("\u2068מאיה\u2069'S PHONE_LEFT"));
            Assert.That(K("<b>4.2</b> m apart · fits 6"), Is.EqualTo("<b>4.2</b>_m apart ·_fits_6"));
        }

        [Test]
        public void KeepIsIdempotentAndLeavesShortCopyAlone()
        {
            foreach (var s in new[] { "TEAM DEATHMATCH · 4:12 LEFT", "Bring their flag to your base. Yours must be home to score.", "a b c d", "<b>4.2</b> m apart · fits 6",
                                      "Turn on RECORD YOUR VIEW, then play a match.", "Open FACE BLUR in Settings to hide it.", "No clips yet", "Need 1 more player" })
                Assert.That(UiText.Keep(UiText.Keep(s)), Is.EqualTo(UiText.Keep(s)), s);
            Assert.That(UiText.Keep(""), Is.EqualTo(""));
            Assert.That(UiText.Keep(null), Is.Null);
            Assert.That(UiText.Keep("READY"), Is.SameAs("READY"));
        }
    }
}
