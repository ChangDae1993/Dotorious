using System.Collections.Generic;
using System.Linq;
using JYW.Game.EventPlay;
using UnityEngine;
using UnityEngine.UI;

namespace Dotorious.Campaign
{
    // This is a view of the authored options. Selection, values, confirmation
    // delay and lifetime all belong to the standard AllinOne choice runner.
    internal sealed class CampaignDecision
    {
        private static readonly Color Gold = new Color32(255,202,112,255);
        private static readonly Color Pale = new Color32(255,248,219,255);
        private static readonly Color Ink = new Color32(12,22,32,249);
        private readonly Text[] labels = new Text[2];
        private readonly Image[] cells = new Image[2];
        private readonly Image[] marks = new Image[2];
        private readonly Text controls;
        private readonly string ready, waiting;

        public CampaignDecision(CampaignStage stage, GridLayoutGroup grid, List<KeyValuePair<int,Button>> buttons,
            EventSO.ChoiceData choice)
        {
            grid.enabled = false;
            var fitter = grid.GetComponent<ContentSizeFitter>();
            if (fitter) fitter.enabled = false;
            var panel = (RectTransform)grid.transform;
            var shade = grid.GetComponent<Image>();
            if (shade) { shade.sprite = null; shade.color = Ink; }
            var canvas = panel.GetComponentInParent<Canvas>();
            canvas.pixelPerfect = true;
            Canvas.ForceUpdateCanvases();
            var viewport = ((RectTransform)canvas.transform).rect;
            panel.anchorMin = panel.anchorMax = new Vector2(.5f,.64f);
            panel.pivot = new Vector2(.5f,.5f);
            panel.anchoredPosition = Vector2.zero;
            panel.sizeDelta = new Vector2(808,322);
            float size = Mathf.Min(1f, viewport.width / 925f, viewport.height / 684f);
            panel.localScale = Vector3.one * size;
            var face = Resources.Load<Font>("Fonts/BlackHanSans-Regular");
            var original = buttons[0].Value.GetComponentInChildren<Text>(true).font;

            Text Caption(string name, float y, int height, int pixels, Color color)
            {
                var t = new GameObject(name, typeof(RectTransform), typeof(Text)).GetComponent<Text>();
                t.transform.SetParent(panel,false);
                JourneyHud.Place(t.rectTransform,24,y,760,height);
                t.font = face ? face : original;
                t.fontSize = pixels;
                t.alignment = TextAnchor.MiddleCenter;
                t.color = color;
                t.raycastTarget = false;
                return t;
            }

            bool fork = choice.Candidates[0].ValueName == "Campaign.MushroomRoute";
            var heading = Caption("Decision", -8, 57, 31, Gold);
            heading.text = (fork ? "갈림길" : "판결") + "     /     " + stage.place;
            JourneyHud.Bar(panel, "Gold leaf", 0, 0, 808, 4, Gold);
            JourneyHud.Bar(panel, "Left rule", 30, -34, 97, 2, new Color32(143,109,62,255));
            JourneyHud.Bar(panel, "Right rule", 681, -34, 97, 2, new Color32(143,109,62,255));
            for (int i = 0; i < buttons.Count; ++i)
            {
                var button = buttons[i].Value;
                button.transition = Selectable.Transition.None;
                var rect = (RectTransform)button.transform;
                JourneyHud.Place(rect, 24, -68 - 98*i, 760, 87);
                var cell = cells[i] = button.GetComponent<Image>();
                cell.sprite = null;
                cell.canvasRenderer.SetColor(Color.white);
                marks[i] = JourneyHud.Bar(rect, "Selected", 0, 0, 7, 87, Gold);
                var text = labels[i] = button.GetComponentInChildren<Text>(true);
                if (face && face.HasCharacter('▶')) text.font = face;
                text.fontSize = 36;
                text.resizeTextForBestFit = true;
                text.resizeTextMinSize = 25;
                text.resizeTextMaxSize = 36;
                text.alignment = TextAnchor.MiddleCenter;
                text.rectTransform.offsetMin = new Vector2(18,0);
                text.rectTransform.offsetMax = new Vector2(-18,0);
            }
            string keys = choice.ConfirmKeys != null && choice.ConfirmKeys.Length > 0
                ? string.Join(" / ",choice.ConfirmKeys.Select(k=>k.ToString())) : "Z / X";
            ready = "방향키로 선택        " + keys + "  결정";
            waiting = keys + " 키를 잠시 떼고 다시 눌러 결정";
            controls = Caption("Controls",-260,50,24,Pale);
            Paint(0,false);
        }

        public void Paint(int focus, bool releasing)
        {
            if (!controls) return;
            controls.text = releasing ? waiting : ready;
            controls.color = releasing ? Gold : new Color32(184,209,205,255);
            for (int i=0;i<labels.Length;i++)
            {
                bool selected = i == focus;
                marks[i].enabled = selected;
                cells[i].color = selected ? new Color32(43,83,92,255) : new Color32(24,39,51,255);
                labels[i].color = selected ? Pale : new Color32(170,184,191,255);
            }
        }
    }
}
