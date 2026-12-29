using UnityEngine;
using UnityEngine.UI;

namespace Dotorious.Campaign
{
    // One dynamic mesh at the world-space point of contact. The two openings
    // in the ring keep the fighters' silhouettes clear at close range.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class StrikeBurst : MaskableGraphic
    {
        private StrikeBurst() => useLegacyMeshGeneration = false;
        private Vector3 contact;
        private float direction, start, life, age;
        private bool victory;

        internal static StrikeBurst Create(Transform parent)
        {
            var node = new GameObject("Impact strokes", typeof(RectTransform), typeof(StrikeBurst));
            var burst = node.GetComponent<StrikeBurst>();
            burst.rectTransform.SetParent(parent, false);
            burst.rectTransform.SetAsFirstSibling();
            burst.raycastTarget = false;
            burst.maskable = false;
            burst.gameObject.SetActive(false);
            return burst;
        }

        internal void Play(Vector3 position, bool right, bool final, Color accent)
        {
            victory = final;
            contact = position;
            direction = right ? 1 : -1;
            color = accent;
            start = Time.unscaledTime;
            life = final ? .46f : .235f;
            gameObject.SetActive(true);
        }

        internal void Track(Camera view)
        {
            if (!gameObject.activeSelf) return;
            age = (Time.unscaledTime - start) / life;
            if (age >= 1 || !view)
            {
                gameObject.SetActive(false);
                return;
            }
            var rect = rectTransform;
            rect.anchorMin = rect.anchorMax = view.WorldToViewportPoint(contact);
            rect.anchoredPosition = Vector2.zero;
            float unit = ((RectTransform)rect.parent).rect.height / (2 * view.orthographicSize);
            rect.sizeDelta = Vector2.one * (unit * (victory ? 3.4f : 1.84f));
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            float radius = rectTransform.rect.width;
            float t = Mathf.Clamp01(age);
            float slide = 1 - (1 - t) * (1 - t) * (1 - t);
            Color32 tint = color;
            Color glow = Color.Lerp(tint, new Color(1f, .98f, .84f), .83f);
            glow.a *= (1 - t) * .96f;

            Vector2 Along(float radians) => new Vector2(Mathf.Cos(radians) * direction, Mathf.Sin(radians));
            void Blade(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color ink, Color tip)
            {
                int index = vh.currentVertCount;
                vh.AddVert(a * radius, ink, Vector2.zero);
                vh.AddVert(b * radius, ink, Vector2.up);
                vh.AddVert(c * radius, tip, Vector2.one);
                vh.AddVert(d * radius, tip, Vector2.right);
                vh.AddTriangle(index, index+1, index+2);
                vh.AddTriangle(index, index+2, index+3);
            }
            // Tangential brush strokes peel off in two broken arcs.
            float r = .14f + .41f * slide;
            for (int side = 0; side < 2; side++)
            {
                float a = .22f + Mathf.PI * side + .92f * t;
                for (int i = 0; i < 23; ++i)
                {
                    float b = a + .09f;
                    float width = (.044f - .0017f * i) * (1 - t);
                    var fade = new Color(color.r, color.g, color.b, .83f * (1 - t));
                    Blade(Along(a) * (r - width), Along(b) * (r - width), Along(b) * r, Along(a) * r, glow, fade);
                    a = b;
                }
            }

            int count = victory ? 23 : 11;
            for (int i = 0; i < count; i++)
            {
                float angle = i * 2.399963f + .37f;
                var axis = Along(angle);
                float front = .22f + (.52f + .09f * (i % 5)) * slide;
                float back = front - (.28f + .07f * (i % 3)) * (1 - t);
                var across = new Vector2(axis.y, -axis.x) * (.014f + .004f * (i % 4)) * (1 - t);
                Vector2 bend = Vector2.down * (t * t * .24f);
                var ember = new Color(color.r, color.g, color.b, (1 - t * t) * .93f);
                Blade(axis * back + bend, axis * (front - .074f) + across + bend, axis * front + bend,
                    axis * (front - .05f) - across + bend, glow, ember);
            }
            if (t < .42f)
            {
                Vector2 slash = Along(.29f);
                var across = new Vector2(slash.y, -slash.x) * (.05f * (1 - t / .42f));
                float length = victory ? .68f + 1.7f * t : .58f + t;
                glow.a *= 1 - t / .42f;
                Blade(-slash * length, across, slash * length, -across, glow, glow);
            }
        }
    }
}
