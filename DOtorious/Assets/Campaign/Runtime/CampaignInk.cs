using UnityEngine;
using UnityEngine.UI;

namespace Dotorious.Campaign
{
    // Brushwork is drawn in the HUD's reference units. It scales independently of
    // the illustrated plate so an ultrawide aspect never stretches the boss.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class CampaignInk : MaskableGraphic
    {
        private CampaignInk() => useLegacyMeshGeneration = false;
        public enum Shape { Wash, Brush, Embers, Wipe }
        private Shape shape;
        private float time;
        private bool reverse;

        public static CampaignInk Add(Transform parent, string label, Shape style, Color tint)
        {
            var item = new GameObject(label, typeof(RectTransform), typeof(CampaignInk)).GetComponent<CampaignInk>();
            item.rectTransform.SetParent(parent, false);
            item.rectTransform.anchorMin = Vector2.zero;
            item.rectTransform.anchorMax = Vector2.one;
            item.rectTransform.offsetMin = item.rectTransform.offsetMax = Vector2.zero;
            item.color = tint;
            item.shape = style;
            item.raycastTarget = false;
            item.SetAllDirty();
            return item;
        }

        public void Animate(float value, bool inverted = false)
        {
            time = value;
            reverse = inverted;
            SetVerticesDirty();
        }

        private static float Grain(int i)
        {
            // Stable flecks across frames without touching gameplay's random sequence.
            uint n = (uint)(i * 1103515245 + 12345);
            n ^= n >> 7;
            n ^= n << 11;
            return (n & 4095) / 4095f;
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = rectTransform.rect;
            Color clear = color;
            clear.a = 0;
            void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color start, Color end)
            {
                int v = vh.currentVertCount;
                vh.AddVert(a, start, Vector2.zero);
                vh.AddVert(b, start, Vector2.up);
                vh.AddVert(c, end, Vector2.one);
                vh.AddVert(d, end, Vector2.right);
                vh.AddTriangle(v, v+1, v+2);
                vh.AddTriangle(v, v+2, v+3);
            }
            if (shape == Shape.Wash)
            {
                Quad(r.min, new Vector2(r.xMin,r.yMax),
                    new Vector2(r.xMin+r.width*.66f,r.yMax), new Vector2(r.center.x, r.yMin), color, clear);
            }
            else if (shape == Shape.Brush)
            {
                const int rows = 38;
                float h = r.height / rows;
                for (int i = 0; i < rows; i++)
                {
                    float y = r.yMin + h*i;
                    float taper = Mathf.Abs(2f*i/rows-1);
                    float l = r.xMin + .025f*r.width*(Grain(i)+taper);
                    float length = r.width*(.84f+.14f*Grain(923+i)-.12f*taper*taper);
                    float tip = l + length, cut = tip-r.width*.16f;
                    Quad(new(l,y),new(l,y+h),new(cut,y+h),new(cut,y),color,color);
                    Quad(new(cut,y),new(cut,y+h),new(tip,y+h),new(tip,y),color,clear);
                }
            }
            else if (shape == Shape.Wipe)
            {
                const int strips=44;
                float h=r.height/strips;
                float edge = Mathf.Lerp(-.31f,1.12f,time);
                for(int i=0;i<strips;i++)
                {
                    float y = r.yMin+h*i;
                    float tip=r.xMin+r.width*(edge+.26f*i/strips+.04f*Grain(77+i));
                    float l=reverse ? tip : r.xMin, u=reverse ? r.xMax : tip;
                    if (u > l) Quad(new(l,y),new(l,y+h),new(u,y+h),new(u,y),color,color);
                }
            }
            else
            {
                for (int i=0; i<62; ++i)
                {
                    float t = Mathf.Repeat(time*(.52f+Grain(i)*.85f)+Grain(i+97),1);
                    float fade = Mathf.Sin(Mathf.PI*t);
                    float x = r.xMin+r.width*(.18f+.83f*Grain(i+28)-.32f*t);
                    float y = r.yMin+r.height*(Grain(i+531)+.19f*t-.08f);
                    var start = new Vector2(x,y);
                    var side = new Vector2(.45f,1f)*(r.height*(.001f+.0036f*Grain(i+55))*fade);
                    var tail = new Vector2(1,-.48f) * (r.height * (.004f+.025f*Grain(i+44)));
                    var tint = color;
                    tint.a *= fade*.85f;
                    Quad(start-side, start+side, start+tail+side*.24f, start+tail, tint, clear);
                }
            }
        }
    }
}
