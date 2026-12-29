using UnityEngine;
using UnityEngine.UI;

namespace Dotorious.Campaign
{
    // Keeps the two original, navigable buttons and their event bindings.
    internal sealed class PauseGuide
    {
        private readonly RectTransform screen;
        private readonly RectTransform page;
        private readonly Text location;
        private readonly RectTransform[] controls;
        private readonly Text header;
        private readonly Image pointer;
        private float lastScale = -1;
        private int lastSelection = -1;

        internal PauseGuide(GameObject panel, Button resume, Button title)
        {
            screen = (RectTransform)panel.transform;
            header = panel.transform.Find("일시 정지").GetComponent<Text>();
            controls = new[] { (RectTransform)resume.transform, (RectTransform)title.transform };
            var ink = new Color32(8, 22, 33, 249);
            var cream = new Color32(255, 242, 207, 255);
            var gold = new Color32(254, 198, 104, 255);
            var pale = new Color32(191, 209, 218, 255);
            var mint = new Color32(125, 224, 211, 255);
            var heading = Resources.Load<Font>("Fonts/BlackHanSans-Regular") ?? header.font;
            var body = Resources.Load<Font>("Fonts/GothicA1-SemiBold") ?? header.font;
            var idle = Resources.Load<Sprite>("Art/Campaign/Objects/PineMenu");
            var active = Resources.Load<Sprite>("Art/Campaign/Objects/PineFocus");
            panel.GetComponent<Image>().color = new Color32(3, 10, 18, 181);
            page = JourneyHud.Bar(screen, "Field notes", 0, 0, 944, 406, ink).rectTransform;
            page.anchorMin = page.anchorMax = page.pivot = Vector2.one * .5f;
            page.SetAsFirstSibling();
            JourneyHud.Bar(page, "Binding", 0, 0, 944, 3, gold);
            JourneyHud.Bar(page, "Seam", 409, -38, 2, 330, new Color32(46, 71, 83, 255));

            Text Label(string name, string words, float x, float y, int size, float w, Color tint, TextAnchor alignment, Font font)
            {
                var t = new GameObject(name, typeof(RectTransform), typeof(Text)).GetComponent<Text>();
                t.rectTransform.SetParent(page, false);
                JourneyHud.Place(t.rectTransform, x, y, w, 40);
                t.font = font;
                t.fontSize = size;
                t.color = tint;
                t.text = words;
                t.raycastTarget = false;
                t.alignment = alignment;
                t.resizeTextForBestFit = true;
                t.resizeTextMinSize = 14;
                t.resizeTextMaxSize = size;
                return t;
            }

            header.font = heading;
            header.color = cream;
            header.fontSize = 46;
            location = Label("Place", "", 20, -33, 21, 370, gold, TextAnchor.MiddleCenter, body);
            Label("Navigation", "Z  선택       X  돌아가기", 20, -326, 19, 370, pale, TextAnchor.MiddleCenter, body);
            Label("Commands", "조작과 연계", 454, -35, 30, 430, cream, TextAnchor.MiddleLeft, heading);
            void Line(int i, string key, string action)
            {
                int y = -88 - i * 42;
                Label(key, key, 454, y, 21, 181, mint, TextAnchor.MiddleLeft, heading);
                Label(action, action, 645, y, 20, 282, pale, TextAnchor.MiddleLeft, body);
            }
            Line(0, "Z   /   X", "3연타   /   도토리 투척");
            Line(1, "Shift", "짧게 회피   /   길게 달리기");
            Line(2, "Shift   →   Z", "공격 직전 회피 후 반격");
            Line(3, "↑ Z   →   C", "띄우기 후 추격 점프");
            Line(4, "공중 Z   →   ↓ Z", "공중 타격 후 내려찍기");
            Line(5, "덩굴에서 V   /   C", "줄 놓기   /   뛰어내리기");
            Line(6, "I   /   1   2   3", "가방   /   소모품 사용");

            foreach (var button in new[] { resume, title })
            {
                var label = button.GetComponentInChildren<Text>(true);
                label.font = heading;
                label.fontSize = 27;
                label.color = cream;
                if (!idle || !active) continue;
                button.image.sprite = idle;
                button.image.color = Color.white;
                button.transition = Selectable.Transition.SpriteSwap;
                button.spriteState = new SpriteState { selectedSprite = active, highlightedSprite = active, pressedSprite = active };
            }
            pointer = JourneyHud.Bar(page, "Selected", 28, 0, 5, 32, gold);
        }

        internal void Open(CampaignStage stage)
        {
            location.text = stage ? stage.number + "    " + stage.place : "";
            Refresh(0);
        }

        internal void Refresh(int selected)
        {
            if (selected != lastSelection)
            {
                pointer.rectTransform.anchoredPosition = new Vector2(28, -176 - 77 * selected);
                lastSelection = selected;
            }
            float scale = Mathf.Min(1f, screen.rect.width / 996, screen.rect.height / 462);
            if (Mathf.Approximately(scale, lastScale)) return;
            lastScale = scale;
            page.localScale = Vector3.one * scale;
            void Place(RectTransform t, float y, float w, float h)
            {
                t.anchorMin = t.anchorMax = t.pivot = Vector2.one * .5f;
                t.localScale = page.localScale;
                t.anchoredPosition = new Vector2(-267, y) * scale;
                t.sizeDelta = new Vector2(w, h);
            }
            Place(header.rectTransform, 99, 360, 70);
            Place(controls[0], 11, 316, 65);
            Place(controls[1], -66, 316, 65);
        }
    }
}
