using UnityEngine;
using UnityEngine.Sprites;
using UnityEngine.UI;

namespace Dotorious.Campaign
{
    // Recompute framing during the actual canvas rebuild. The Scene/Game views
    // and a windowed player can resize between the animation and the draw.
    internal sealed class BossIllustration : Image
    {
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (!sprite) return;
            var area = rectTransform.rect;
            if (area.width <= 0 || area.height <= 0) return;
            var uv = DataUtility.GetOuterUV(sprite);
            float aspect = sprite.rect.width / sprite.rect.height;
            float width = Mathf.Max(area.height * aspect, Mathf.Min(area.width, area.height * 1.94f));
            float height = width / aspect;
            float overhang = area.width - width;
            // Each painting reserves its left for the name. Anchor to the
            // subject on the right, then feather into the ink on wide displays.
            float left = area.xMin + overhang * (overhang > 0 ? 1f : .69f);
            float bottom = area.center.y - height / 2f;
            float fringe = overhang > 0 ? .22f : .10f;
            var clear = color;
            clear.a = 0;
            Edge(0f, overhang > 0 ? clear : color);
            Edge(fringe, color);
            Edge(1f, color);
            for (int start = 0; start < 4; start += 2)
            {
                mesh.AddTriangle(start,start+1,start+3);
                mesh.AddTriangle(start,start+3,start+2);
            }
            void Edge(float t, Color tint)
            {
                float x = left + width*t, u = Mathf.Lerp(uv.x,uv.z,t);
                mesh.AddVert(new Vector2(x,bottom),tint,new Vector2(u,uv.y));
                mesh.AddVert(new Vector2(x,bottom+height),tint,new Vector2(u,uv.w));
            }
        }
    }
}
