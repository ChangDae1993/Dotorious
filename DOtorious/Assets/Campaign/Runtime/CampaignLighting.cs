using System.Collections.Generic;
using JYW.Game.ObjectMaker;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Dotorious.Campaign
{
    // World-space accents share one falloff mask. They never participate in
    // collision, actor facing, camera framing or input.
    internal sealed class CampaignLighting
    {
        private readonly Sprite falloff;
        private readonly List<(ObjectActor2D actor, SpriteRenderer shadow)> shadows = new();
        private readonly List<(SpriteRenderer glow, float intensity)> lights = new();
        private readonly RaycastHit2D[] hits = new RaycastHit2D[4];
        private ContactFilter2D floorFilter;
        private static readonly Color Shade = new(.06f, .08f, .16f, .52f);

        public CampaignLighting()
        {
            floorFilter.SetLayerMask(LayerMask.GetMask("Ground"));
            floorFilter.useTriggers = false;
            const int size = 64;
            var mask = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "Ground falloff", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (x + .5f) * 2 / size - 1;
                float v = (y + .5f) * 2 / size - 1;
                float a = Mathf.Clamp01(1 - u * u - v * v);
                pixels[x + y * size] = new Color32(255, 255, 255, (byte)(255 * a * a));
            }
            mask.SetPixels32(pixels);
            mask.Apply(false, true);
            falloff = Sprite.Create(mask, new Rect(0, 0, size, size), Vector2.one * .5f,
                size, 0, SpriteMeshType.FullRect);
        }

        public void Dispose()
        {
            if (!falloff) return;
            Object.Destroy(falloff.texture);
            Object.Destroy(falloff);
        }

        private SpriteRenderer Accent(Transform owner, int order, Color color, Vector2 at, Vector2 size)
        {
            var go = new GameObject(color.r > .5f ? "Light spill" : "Ground shadow");
            go.transform.SetParent(owner, false);
            go.transform.localPosition = at;
            go.transform.localScale = new Vector3(size.x, size.y, 1);
            var item = go.AddComponent<SpriteRenderer>();
            item.sprite = falloff;
            item.color = color;
            item.sortingOrder = order;
            return item;
        }

        public void Village(Transform world)
        {
            foreach (var item in world.GetComponentsInChildren<SpriteRenderer>(true))
            {
                if (!item.sprite) continue;
                if (item.name.StartsWith("Winter ", System.StringComparison.Ordinal))
                {
                    GroundProp(item);
                    continue;
                }
                switch (item.name)
                {
                    case "House":
                    case "HouseDamaged":
                    case "Well":
                    case "Keeper":
                    case "Villager":
                        GroundProp(item);
                        break;
                }
            }
        }

        public void GroundProp(SpriteRenderer item, bool clue = false)
        {
            if (!item.sprite) return;
            var rect = item.sprite.bounds;
            float w = rect.size.x, h = rect.size.y;
            var foot = new Vector2(rect.center.x, rect.min.y);
            string art = item.sprite.name;
            float width = art == "Villager" ? .95f : 1.36f;
            // The lamp stands on the left side of the painting.
            if (art == "Lantern") { foot.x -= .17f * w; width = .78f; }
            int order = item.sortingOrder;
            if (art != "CaveLamp")
                Accent(item.transform, order - 1, Shade, foot, new Vector2(w * width, .155f * h));
            if (clue)
            {
                var rim = new Color(.98f, .85f, .42f, .28f);
                Accent(item.transform, order - 1, rim, rect.center, new Vector2(w + h, h * 1.8f));
            }
            // Positions are relative to the art, so resized and moved props retain their light.
            switch (art)
            {
                case "House": Light(.30f, .35f, .52f, .24f); break;
                case "AcornTower": Light(.31f, .21f, .52f, .23f); Light(.48f,.48f,.35f,.21f); break;
                case "NeighbourHouses": Light(.35f,.4f,.75f,.21f); break;
                case "AcornLamp": Light(item.flipX ? .29f : .71f, .55f, 1.26f, .43f); break;
                case "AcornCrates": Light(.33f,.86f,1.32f,.38f); break;
                case "CaveLamp": Light(.51f,.22f,.98f,.39f); break;
                case "HouseDamaged": Light(.22f, .34f, .42f, .16f); break;
                case "Lantern": Light(.74f, .52f, 1.18f, .32f); break;
                case "Gate": Light(.5f, .41f, 1.35f, .16f); break;
            }

            void Light(float x, float y, float diameter, float intensity)
            {
                var point = (Vector2)rect.min + new Vector2(w * x, h * y);
                var glow = Accent(item.transform, order + 1, new Color(1, .64f, .19f, intensity),
                    point, Vector2.one * (h * diameter));
                lights.Add((glow, intensity));
            }
        }

        // All nine sections share a continuous board. Attach detail once to
        // solid surfaces and keep the bright traversal anchors in front of it.
        public void DressTunnels(Transform root)
        {
            var moss = Resources.Load<Sprite>("Art/Campaign/Objects/LichenRocks");
            var timber = Resources.Load<Sprite>("Art/Campaign/Objects/AcornCrates");
            var vines = Resources.Load<Sprite>("Art/Campaign/Objects/HangingRoots");
            var lamp = Resources.Load<Sprite>("Art/Campaign/Objects/CaveLamp");
            var layers = LayerMask.GetMask("Ground");
            Set(moss, 19.3f, 5.4f, 1.1f);
            Set(lamp, 27, 5.15f, 1);
            Set(vines, 30.3f, 5.6f, 1.42f);
            Set(moss, 37, 5.3f, .8f, true);
            Set(vines, 50.42f, 5.1f, 1.28f, true);
            Set(lamp, 53, 5.23f, .9f);
            Set(moss, 64.2f, 5.6f, .92f);
            Set(moss, 74.2f, 5.3f, .89f, true);
            Set(vines, 79.75f, 5.22f, 1.3f);
            Set(lamp, 82.15f, 5.04f, .88f);
            Set(moss, 84.21f, 5.3f, .75f);
            Set(vines, 87.75f, 5.2f, 1.12f, true);
            Set(lamp, 91.2f, 5.26f, 1.04f);
            Set(moss, 103, 11.95f, 1.17f);
            Set(moss, 115, 5.3f, .92f, true);
            Set(lamp, 128, 5.4f, .9f);
            Set(moss, 140.1f, 6.9f, .8f);
            Set(vines, 148.2f, 3, 1.46f);
            Set(lamp, 155, 2.92f, .78f);
            Set(moss, 176.4f, 25.1f, .73f);
            Set(moss, 191, 13, 1.17f);
            Set(lamp, 204.1f, 5.34f, .84f);
            Set(vines, 216.17f, 5.23f, 1.15f, true);
            Set(moss, 225.63f, 5.6f, .97f);
            Set(vines, 232.86f, 6.1f, 1.25f);
            Set(lamp, 242.6f, 4.21f, .91f);
            Set(moss, 265.37f, 5.52f, .87f);
            Set(timber, 277.46f, 6.74f, .97f);
            Set(vines, 279.1f, 7.83f, 1.57f, true);
            Set(lamp, 280.1f, 7.45f, .85f);
            Set(timber, 289.56f, 7.21f, 1.23f);
            Set(lamp, 301.31f, 7.58f, 1);
            Set(timber, 313, 6.92f, .94f);
            Set(moss, 322.6f, 6.8f, .86f);
            Set(lamp, 331, 5.79f, .8f);
            Set(timber, 339.25f, 5.71f, 1.1f);

            void Set(Sprite sprite, float x, float y, float scale, bool mirrored = false)
            {
                if (!sprite) return;
                bool overhead = sprite == lamp || sprite == vines;
                var direction = overhead ? Vector2.up : Vector2.down;
                var surface = Physics2D.Raycast(new Vector2(x, y), direction, overhead ? 5 : 3, layers);
                if (!surface.collider || surface.distance < .03f || surface.collider.isTrigger ||
                    Vector2.Dot(surface.normal, direction) > -.86f) return;
                float height = sprite.bounds.size.y * scale;
                if (overhead && surface.distance < height + .28f) return;
                if (!overhead)
                {
                    float half = sprite.bounds.extents.x * scale * .78f;
                    if (!Supported(x - half) || !Supported(x + half)) return;
                    bool Supported(float sample)
                    {
                        var edge = Physics2D.Raycast(new Vector2(sample, surface.point.y + .28f), Vector2.down, .43f, layers);
                        return edge.collider && edge.distance > .13f;
                    }
                }
                var item = new GameObject(sprite.name).AddComponent<SpriteRenderer>();
                item.transform.SetParent(root, false);
                item.sprite = sprite;
                item.flipX = mirrored;
                item.transform.localScale = Vector3.one * scale;
                item.transform.position = surface.point - direction * (height * .5f - (overhead ? .19f : .085f));
                item.sortingOrder = -12;
                item.color = sprite == lamp ? new Color(.91f,.88f,.87f) : new Color(.62f,.68f,.73f);
                if (sprite != vines) GroundProp(item);
            }
        }

        public void Track(ObjectActor2D actor)
        {
            var shadow = Accent(actor.transform.parent, 6, Shade, Vector2.zero, Vector2.one);
            shadow.enabled = false;
            shadows.Add((actor, shadow));
        }

        public void Tick()
        {
            for (int i = lights.Count - 1; i >= 0; i--)
            {
                var (glow, intensity) = lights[i];
                if (!glow) { lights.RemoveAt(i); continue; }
                float t = Time.time * 2.1f + glow.transform.position.x;
                var color = glow.color;
                color.a = intensity * (1 + .10f * Mathf.Sin(t) + .04f * Mathf.Sin(t * 2.7f));
                glow.color = color;
            }
            for (int i = shadows.Count - 1; i >= 0; i--)
            {
                var (actor, shadow) = shadows[i];
                if (!shadow || !actor || actor.IsDead)
                {
                    if (shadow) Object.Destroy(shadow.gameObject);
                    shadows.RemoveAt(i);
                    continue;
                }
                shadow.enabled = ProjectShadow(actor, shadow);
            }
        }

        private bool ProjectShadow(ObjectActor2D actor, SpriteRenderer shadow)
        {
            var art = actor.SpriteRenderer;
            if (!art || !art.enabled || !art.gameObject.activeInHierarchy || !actor.BodyCollider) return false;
            Bounds bounds = actor.BodyCollider.bounds;
            if (bounds.size.y <= 0) return false;
            // Sample the local physics scene too when the storyboard runs additively.
            var origin = new Vector2(actor.transform.position.x, bounds.min.y + .28f);
            int count = actor.gameObject.scene.GetPhysicsScene2D().Raycast(origin, Vector2.down, 3.1f,
                floorFilter, hits);
            for (int i = 0; i < count; i++)
            {
                var hit = hits[i];
                if (hit.normal.y < .55f || hit.fraction <= 0) continue;
                float strength = 1 - Mathf.SmoothStep(0, 1, (hit.distance - .28f) / 2.8f);
                float width = Mathf.Clamp(bounds.size.x * 1.7f, .85f, 3.2f);
                shadow.transform.SetPositionAndRotation(hit.point,
                    Quaternion.FromToRotation(Vector3.up, hit.normal));
                shadow.transform.localScale = new Vector3(width * (.7f + .3f * strength), width * .21f, 1);
                var color = Shade;
                color.a *= strength * art.color.a;
                shadow.color = color;
                return true;
            }
            return false;
        }
    }
}
