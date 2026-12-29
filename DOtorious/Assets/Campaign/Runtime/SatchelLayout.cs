using JYW.Game.EventPlay;
using UnityEngine;
using UnityEngine.UI;

namespace Dotorious.Campaign
{
    // Uses the existing satchel buttons. Item ownership, ordering, availability,
    // prices, key bindings and saving are all handled by CampaignSatchel.
    internal sealed class SatchelLayout
    {
        private static readonly Color Gold = new Color32(255, 205, 117, 255);
        private static readonly Color Cream = new Color32(255, 248, 223, 255);
        private static readonly Color Muted = new Color32(176, 199, 204, 255);
        private static readonly Color Line = new Color32(122, 171, 179, 78);
        private static readonly Color Blue = new Color32(26, 46, 57, 255);
        private static readonly Color Teal = new Color32(36, 91, 99, 255);
        private static readonly Color Sea = new Color32(132, 231, 212, 255);
        private const string Art = "Art/Campaign/Inventory/";
        private readonly AllinOneManager.CampaignSatchelView ui;
        private readonly Sprite[] growth, skills;
        private readonly RectTransform panel, viewport;
        private readonly Font title, body;
        private readonly Text controls, statDetails, trade;
        private readonly Image tradeImage, statImage, receipt;
        private readonly Image[] indicators;
        private readonly Image[] tabLines;
        private readonly Text[] tabText;

        internal static Sprite Skill(string name)
        {
            string image = name switch
            {
                "나무 망치" => "Mallet",
                "뿌리 꿰뚫기" => "Thorn",
                "도토리 던지기" => "AcornThrow",
                "도토리 돌진" => "Rush",
                _ => null
            };
            return image == null ? null : Resources.Load<Sprite>(Art + image);
        }

        internal SatchelLayout(AllinOneManager.CampaignSatchelView ui, Transform parent)
        {
            this.ui = ui;
            panel = (RectTransform)parent;
            viewport = (RectTransform)parent.parent;
            var fallback = ui.summary.font;
            title = Resources.Load<Font>("Fonts/BlackHanSans-Regular") ?? fallback;
            body = Resources.Load<Font>("Fonts/GothicA1-SemiBold") ?? fallback;
            Sprite Load(string name) => Resources.Load<Sprite>(Art + name);
            growth = new[] { Load("Power"), Load("Heart"), Load("Wings"), Load("Luck") };
            skills = new[] { Load("Mallet"), Load("Thorn"), Load("AcornThrow"), Load("Rush") };
            panel.pivot = new Vector2(.5f,.5f);
            panel.sizeDelta = new Vector2(1072, 676);
            panel.anchoredPosition = Vector2.zero;
            panel.GetComponent<Image>().color = new Color32(11, 24, 35, 253);
            viewport.GetComponent<Image>().color = new Color32(2, 9, 17, 196);
            var top = panel.Find("상단 선").GetComponent<Image>();
            top.color = Gold;
            JourneyHud.Place(top.rectTransform, 0, 0, 1072, 4);
            var toast = ui.toast;
            Format(toast, body, 22, Cream);
            toast.alignment = TextAnchor.MiddleCenter;
            toast.rectTransform.pivot = new Vector2(.5f, .5f);
            toast.rectTransform.anchoredPosition = new Vector2(0, -40);
            toast.raycastTarget = false;
            receipt = JourneyHud.Bar(toast.transform.parent, "Loot", 0, 0, 0, 0, new Color32(8, 23, 35, 237));
            var paper = receipt.rectTransform;
            paper.SetSiblingIndex(toast.transform.GetSiblingIndex());
            paper.anchorMin = paper.anchorMax = new Vector2(.5f, 1);
            paper.pivot = new Vector2(.5f, .5f);
            paper.anchoredPosition = toast.rectTransform.anchoredPosition;
            JourneyHud.Bar(paper, "Gold", 0, 0, 4, 0, Gold);
            receipt.gameObject.SetActive(false);
            var bag = Load("TravellersBag");
            Image Picture(string name, Sprite asset, float x, float y, float width, float height)
            {
                var image = JourneyHud.Bar(panel, name, x, y, width, height, Color.white);
                image.sprite = asset;
                image.preserveAspect = true;
                return image;
            }
            Picture("Bag", bag, 29, -19, 93, 81);
            var header = panel.Find("가방 제목").GetComponent<Text>();
            JourneyHud.Place(header.rectTransform, 138, -13, 510, 56);
            Format(header, title, 41, Cream);
            JourneyHud.Place(ui.summary.rectTransform, 139, -61, 735, 42);
            Format(ui.summary, body, 22, Gold);
            JourneyHud.Place((RectTransform)ui.close.transform, 908, -33, 129, 48);
            ui.close.targetGraphic.color = Blue;
            Format(ui.close.GetComponentInChildren<Text>(true), title, 22, Cream);
            Format(ui.toast, body, 23, Cream);
            tabText = new Text[ui.tabs.Length];
            tabLines = new Image[ui.tabs.Length];
            for (int i=0; i<ui.tabs.Length; i++)
            {
                var tab = ui.tabs[i];
                JourneyHud.Place((RectTransform)tab.transform, 34+203*i, -118, 193, 54);
                tabLines[i] = JourneyHud.Bar(tab.transform, "Accent", 0, -50, 193, 4, Gold);
                tabText[i] = tab.GetComponentInChildren<Text>(true);
                Format(tabText[i], title, 26, Cream);
            }
            JourneyHud.Place(ui.help.rectTransform, 35, -177, 1000, 61);
            Format(ui.help, body, 21, Muted);
            indicators = new Image[ui.cards.Length];
            for (int i=0; i<ui.cards.Length; i++)
            {
                var card = (RectTransform)ui.cards[i].transform;
                JourneyHud.Place(card, 34 + 508*(i/4), -239 - 89*(i%4), 496, 79);
                indicators[i] = JourneyHud.Bar(card, "Selection", 0, 0, 5, 79, Gold);
                JourneyHud.Place(ui.cardIcons[i].rectTransform, 15, -10, 60, 59);
                ui.cardIcons[i].preserveAspect = true;
                JourneyHud.Place(ui.cardNames[i].rectTransform, 90, -7, 393, 35);
                JourneyHud.Place(ui.cardDetails[i].rectTransform, 90, -41, 393, 31);
                Format(ui.cardNames[i], title, 24, Cream);
                Format(ui.cardDetails[i], body, 19, Muted);
            }
            JourneyHud.Bar(panel, "Footer", 34, -604, 1004, 2, Line);
            JourneyHud.Place(ui.status.rectTransform, 36, -611, 533, 53);
            Format(ui.status, body, 20, Gold);
            ui.status.alignment = TextAnchor.MiddleLeft;
            controls = Label("Controls", 564, -611, 471, 53, 20, Cream);
            controls.alignment = TextAnchor.MiddleRight;
            statImage = Picture("Power", growth[0], 690, -254, 164, 149);
            statDetails = Label("Current stats", 552, -409, 466, 145, 23, Sea);
            tradeImage = Picture("Caravan", bag, 389, -232, 294, 221);
            trade = Label("Trading hours", 100, -464, 872, 67, 25, Gold);
        }

        private static void Format(Text t, Font face, int size, Color tint)
        {
            t.font = face;
            t.color = tint;
            t.fontSize = size;
            t.resizeTextForBestFit = true;
            t.resizeTextMinSize = Mathf.Min(16, size);
            t.resizeTextMaxSize = size;
        }

        private Text Label(string name, float x, float y, float w, float h, int size, Color tint)
        {
            var t = new GameObject(name, typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            t.rectTransform.SetParent(panel,false);
            JourneyHud.Place(t.rectTransform,x,y,w,h);
            t.alignment = TextAnchor.MiddleCenter;
            t.raycastTarget = false;
            Format(t, body, size, tint);
            return t;
        }

        internal void Notice(string message)
        {
            var toast = ui.toast;
            toast.text = ui.status.text = message;
            bool show = !string.IsNullOrEmpty(message);
            receipt.gameObject.SetActive(show);
            if (!show) return;

            // Keep the currency line and item or growth information together.
            // Measure in the actual font before deciding where to break.
            float width = toast.preferredWidth;
            int split = message.IndexOf("   ·   ", System.StringComparison.Ordinal);
            if (width > 588 && split >= 0)
            {
                toast.text = message.Substring(0, split) + "\n" + message.Substring(split + 7);
                width = toast.preferredWidth;
            }
            float height = toast.text.Contains("\n") || width > 652 ? 56 : 36;
            toast.rectTransform.sizeDelta = new Vector2(Mathf.Clamp(width + 6, 170, 660), height);
            receipt.rectTransform.sizeDelta = toast.rectTransform.sizeDelta + new Vector2(42, 8);
            ((RectTransform)receipt.transform.GetChild(0)).SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height + 8);
        }

        public void Fit()
        {
            var bounds = viewport.rect;
            float size = Mathf.Min(1f, (bounds.width-54)/1072f, (bounds.height-38)/676f);
            panel.localScale = Vector3.one * Mathf.Clamp(size, .25f, 1f);
        }

        public void Select(int tab)
        {
            Fit();
            for(int i=0; i<ui.tabs.Length; i++)
            {
                bool active = i == tab;
                ui.tabs[i].targetGraphic.color = active ? Teal : Blue;
                tabLines[i].enabled = active;
                tabText[i].color = active ? Cream : Muted;
            }
            statImage.enabled = statDetails.enabled = false;
            tradeImage.enabled = trade.enabled = false;
        }

        public void Growth(int hp, int armor, float speed)
        {
            for (int i=0; i<growth.Length; i++) ui.cardIcons[i].sprite = growth[i];
            statImage.enabled = statDetails.enabled = true;
            statDetails.text = $"최대 체력     {hp}\n방어     {armor}\n이동 속도     {speed:0.0}";
        }

        public void SkillCards(int slot, int id)
        {
            ui.cardIcons[slot].sprite = ui.cardIcons[slot+4].sprite = skills[id-1];
        }

        public void ClosedShop()
        {
            trade.enabled = tradeImage.enabled = true;
            trade.text = ui.help.text;
            ui.help.text = "";
        }

        public void Focus(int index)
        {
            if (statImage.enabled) statImage.sprite = growth[Mathf.Clamp(index,0,3)];
            controls.text = index < 0 ? "← →   탭 전환      Z   항목 선택      X   닫기" :
                "방향키   항목 이동      Z   결정      X   뒤로";
            if (trade.enabled) controls.text = "← →   탭 전환      X   닫기";
            for (int i=0; i<ui.cards.Length; i++)
            {
                bool chosen = i == index;
                bool available = ui.cards[i].interactable;
                indicators[i].enabled = chosen;
                ui.cards[i].targetGraphic.color = chosen ? Teal : available ? Blue : new Color32(22, 36, 46, 255);
                ui.cardNames[i].color = chosen ? Gold : available ? Cream : Muted;
                ui.cardDetails[i].color = chosen ? Cream : available ? Sea : Muted;
                ui.cardIcons[i].color = available || chosen ? Color.white : new Color32(199, 199, 202, 225);
            }
        }
    }
}
