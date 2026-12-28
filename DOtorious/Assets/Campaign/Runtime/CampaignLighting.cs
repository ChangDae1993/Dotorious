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
