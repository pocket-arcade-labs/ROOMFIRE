using Roomfire.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace Roomfire.UI.V2
{
    /// <summary>
    /// Settings > About > Licences: the full licence of every third-party font and library in the app
    /// (Saira, Rubik and Inter under the SIL OFL 1.1, ZXing.Net under Apache 2.0), read from
    /// Resources/UI/v2/Legal in the order its index.txt gives ("file | heading"). A heading in label caps,
    /// the text as body copy reflowed into paragraphs (UiText.ReflowLicence), in a scroll view on one
    /// plate with the "more below" fade. Both licences require the
    /// text to travel with every copy, so it ships in the player, not only in the repo.
    /// </summary>
    [UxmlElement]
    public partial class RfLicences : VisualElement
    {
        public const string Folder = "UI/v2/Legal/";
        private readonly ScrollView _scroll;

        public RfLicences()
        {
            AddToClassList("rf-licences");
            // No scrollers at all: the hit boxes of what scrolls reach past its sides, and a vertical view's
            // horizontal scroller would show for them (Auto).
            _scroll = new ScrollView(ScrollViewMode.Vertical)
            {
                verticalScrollerVisibility = ScrollerVisibility.Hidden,
                horizontalScrollerVisibility = ScrollerVisibility.Hidden,
            };
            _scroll.AddToClassList("rf-licences__scroll");
            Add(_scroll);
            Add(new RfScrollFade());
            Load();
        }

        private void Load()
        {
            var index = Resources.Load<TextAsset>(Folder + "index");
            if (index == null) return;
            foreach (var raw in index.text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                int bar = line.IndexOf('|');
                if (bar < 0) continue;
                string file = line.Substring(0, bar).Trim(), heading = line.Substring(bar + 1).Trim();
                var text = Resources.Load<TextAsset>(Folder + file);
                if (text == null) continue;
                var item = RfDom.El(_scroll, "rf-licences__item");
                RfDom.Text(item, UiText.Caps(heading), "rf-licences__head rf-t-label");
                // One label per paragraph, reflowed (no 70-column wrap, no rules of dashes): it reads as a
                // finished screen, and no single label carries 11k characters of glyphs. Typeset as all copy
                // is (UiText.Keep): "the License." never stands alone on a paragraph's last line.
                foreach (var para in UiText.ReflowLicence(text.text))
                    RfDom.Text(item, UiText.Keep(para), "rf-licences__text rf-t-body");
            }
        }
    }
}
