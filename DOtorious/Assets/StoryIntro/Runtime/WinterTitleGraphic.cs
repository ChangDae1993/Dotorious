using UnityEngine;
using UnityEngine.UI;

namespace Dotorious.StoryIntro
{
    // One unlit canvas mesh for the whole title. Keep snowfall independent of gameplay RNG.
    internal sealed class WinterTitleGraphic : MaskableGraphic
    {
        private RectTransform selection;
        private Text instructions;
        private float selectionAge;
        private float clock;
        private bool leaving;

        internal static WinterTitleGraphic Attach(Transform title)
        {
            var layer = new GameObject("Winter light", typeof(RectTransform), typeof(CanvasRenderer), typeof(WinterTitleGraphic));
            var graphic = layer.GetComponent<WinterTitleGraphic>();
            graphic.raycastTarget = false;
            var rect = graphic.rectTransform;
            rect.SetParent(title, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            rect.SetSiblingIndex(1); // Above the veil, below the logo and the buttons.
            var face = Resources.Load<Font>("Fonts/GothicA1-SemiBold");
            if (face)
            {
                var hint = new GameObject("Keyboard", typeof(RectTransform), typeof(Text), typeof(Shadow)).GetComponent<Text>();
                hint.rectTransform.SetParent(rect, false);
                hint.rectTransform.anchoredPosition = new Vector2(0, -173);
                hint.rectTransform.sizeDelta = new Vector2(352, 28);
                hint.alignment = TextAnchor.MiddleCenter;
                hint.font = face;
                hint.fontSize = 16;
                hint.raycastTarget = false;
                hint.color = new Color32(228, 235, 239, 255);
                hint.GetComponent<Shadow>().effectColor = new Color32(0, 12, 26, 220);
                hint.text = "↑ ↓   이동        Z   선택";
                graphic.instructions = hint;
            }
            return graphic;
        }

        internal void Select(RectTransform button)
        {
            selection = button;
            selectionAge = 0;
        }

        internal void FadeOut()
        {
            leaving = true;
            CrossFadeAlpha(0, .35f, true);
            if (instructions) instructions.CrossFadeAlpha(0, .22f, true);
        }

        private void Update()
        {
            if (leaving) return;
            selectionAge += Time.unscaledDeltaTime;
            clock += Time.unscaledDeltaTime;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var bounds = rectTransform.rect;
            for (int i = 0; i < 86; ++i)
            {
                float phase = Mathf.Repeat(i * .618034f + clock * (.018f + .006f * (i % 5)), 1);
                float u = Mathf.Repeat(i * .414214f + .016f * Mathf.Sin(i + clock * .83f) + clock * .006f, 1);
                float size = 1 + i % 3;
                var tint = new Color(.85f, .94f, 1, (.25f + .12f * size) * Mathf.Clamp01(8 * Mathf.Min(phase, 1 - phase)));
                Quad(mesh, Mathf.Round(bounds.xMin + u * bounds.width), Mathf.Round(bounds.yMax - phase * bounds.height), size, size, tint);
            }
            if (!selection || !selection.gameObject.activeInHierarchy) return;

            // Follow the selected button in canvas coordinates even on an ultrawide window.
            Vector3 point = rectTransform.InverseTransformPoint(selection.position);
            float x = point.x, y = point.y;
            float w = selection.rect.width * .5f, h = selection.rect.height * .5f;
            float extend = 13 + 5 * Mathf.Exp(-selectionAge * 14f);
            var brass = new Color32(247, 201, 112, 255);
            var dark = new Color32(173, 112, 46, 190);
            for (int side = -1; side <= 1; side += 2)
            {
                float edge = x + side * (w + 2);
                Quad(mesh, edge - 1, y - h, 2, 2*h, brass);
                for (int top = -1; top <= 1; top += 2)
                {
                    float corner = y + top * (h + 1);
                    Quad(mesh, edge - (side > 0 ? 19 : 1), corner - 1, 20, 2, brass);
                    if (side == 1) Quad(mesh, x - w + 17, corner - 1, 2*w - 34, 2, dark);
                }
                float jewel = edge + side * (extend + 6);
                Quad(mesh, edge + (side > 0 ? 0 : -extend), y - 1, extend, 2, brass);
                Quad(mesh, jewel - 4, y - 1, 8, 2, brass);
                Quad(mesh, jewel - 2, y - 3, 4, 6, brass);
                Quad(mesh, jewel - 1, y - 4, 2, 8, brass);
            }
        }

        private static void Quad(VertexHelper mesh, float x, float y, float width, float height, Color32 tint)
        {
            int first = mesh.currentVertCount;
            mesh.AddVert(new Vector3(x, y), tint, Vector2.zero);
            mesh.AddVert(new Vector3(x, y + height), tint, Vector2.zero);
            mesh.AddVert(new Vector3(x + width, y + height), tint, Vector2.zero);
            mesh.AddVert(new Vector3(x + width, y), tint, Vector2.zero);
            mesh.AddTriangle(first, first + 1, first + 2);
            mesh.AddTriangle(first, first + 2, first + 3);
        }
    }
}
