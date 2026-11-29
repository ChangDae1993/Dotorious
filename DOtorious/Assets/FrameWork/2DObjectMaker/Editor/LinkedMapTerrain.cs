using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using UnityEditor;
using UnityEngine;

namespace JYW.Game.ObjectMaker.Editor
{
    /// <summary>Updates a registered terrain in place, retaining the native sprite resolution and prefab identity.</summary>
    public sealed class LinkedMapTerrain
    {
        private static readonly Dictionary<string, LinkedMapTerrain> targets = new Dictionary<string, LinkedMapTerrain>();
        private readonly string prefabGuid, textureGuid, embeddedImageHash;
        private WeakReference<byte[]> lastImage;
        private bool lastMatched;

        private LinkedMapTerrain(string prefab, string texture, string embeddedImage)
        {
            prefabGuid = prefab; textureGuid = texture; embeddedImageHash = embeddedImage;
        }

        public string PrefabPath => AssetDatabase.GUIDToAssetPath(prefabGuid);
        public static void Register(string draftGuid, string prefabGuid, string textureGuid, string embeddedImageHash)
        {
            targets[draftGuid] = new LinkedMapTerrain(prefabGuid, textureGuid, embeddedImageHash);
        }
        public static LinkedMapTerrain Find(string draftGuid)
        {
            return !string.IsNullOrEmpty(draftGuid) && targets.TryGetValue(draftGuid, out var target) ? target : null;
        }
        public bool UsesOriginalPainting(byte[] png)
        {
            if (png == null) return false;
            if (lastImage != null && lastImage.TryGetTarget(out var previous) && previous == png) return lastMatched;
            using (var sha = SHA256.Create())
                lastMatched = string.Equals(BitConverter.ToString(sha.ComputeHash(png)).Replace("-", ""), embeddedImageHash, StringComparison.OrdinalIgnoreCase);
            lastImage = new WeakReference<byte[]>(png);
            return lastMatched;
        }

        public void Apply(Texture2D canvas, float pixelsPerUnit, IList<RectInt> rectangles, bool preservePainting)
        {
            string path = PrefabPath;
            string imagePath = AssetDatabase.GUIDToAssetPath(textureGuid);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var sprite = prefab ? prefab.GetComponent<SpriteRenderer>()?.sprite : null;
            if (!sprite || string.IsNullOrEmpty(imagePath) || AssetDatabase.GetAssetPath(sprite) != imagePath)
                throw new InvalidOperationException("연결된 지형 Prefab과 원래 Sprite 참조를 확인하세요.");
            if (!AssetDatabase.IsOpenForEdit(path) || !AssetDatabase.IsOpenForEdit(imagePath))
                throw new IOException("연결된 지형 Prefab과 PNG를 편집할 수 없습니다.");
            int detail = Mathf.RoundToInt(sprite.pixelsPerUnit / pixelsPerUnit);
            if (detail < 1 || Mathf.Abs(sprite.pixelsPerUnit - pixelsPerUnit * detail) > .0001f ||
                Mathf.Abs(sprite.bounds.size.x - canvas.width / pixelsPerUnit) > .005f ||
                Mathf.Abs(sprite.bounds.size.y - canvas.height / pixelsPerUnit) > .005f)
                throw new InvalidOperationException("연결된 지형은 원래 도화지 크기와 Pixels / Unit을 유지해야 합니다.");
            if (rectangles.Count == 0) throw new InvalidOperationException("보이는 지형이 없습니다.");

            byte[] priorImage = File.ReadAllBytes(imagePath), priorPrefab = File.ReadAllBytes(path);
            var display = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            GameObject editable = null;
            bool touchedPrefab = false, touchedImage = false;
            try
            {
                if (!display.LoadImage(priorImage) || display.width != canvas.width * detail || display.height != canvas.height * detail)
                    throw new InvalidOperationException("연결된 지형 PNG의 해상도가 도화지와 맞지 않습니다.");
                bool imageChanged = UpdatePixels(display, canvas, detail, preservePainting);
                editable = PrefabUtility.LoadPrefabContents(path);
                var source = editable.GetComponent<PolygonCollider2D>();
                var composite = editable.GetComponent<CompositeCollider2D>();
                if (!source || !composite) throw new InvalidOperationException("연결된 지형에 PolygonCollider2D와 CompositeCollider2D가 필요합니다.");
                if (UpdatePaths(source, rectangles, canvas.width, canvas.height, pixelsPerUnit))
                {
                    PrefabUtility.RecordPrefabInstancePropertyModifications(source);
                    composite.GenerateGeometry();
                    if (composite.shapeCount == 0) throw new InvalidOperationException("충돌을 생성하지 못했습니다.");
                    PrefabUtility.RecordPrefabInstancePropertyModifications(composite);
                    touchedPrefab = true;
                    PrefabUtility.SaveAsPrefabAsset(editable, path, out bool saved);
                    if (!saved) throw new IOException("연결된 지형 Prefab을 저장하지 못했습니다.");
                }
                if (imageChanged)
                {
                    byte[] png = display.EncodeToPNG();
                    touchedImage = true;
                    File.WriteAllBytes(imagePath, png);
                    AssetDatabase.ImportAsset(imagePath, ImportAssetOptions.ForceSynchronousImport);
                }
            }
            catch
            {
                if (touchedPrefab) { File.WriteAllBytes(path, priorPrefab); AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport); }
                if (touchedImage) { File.WriteAllBytes(imagePath, priorImage); AssetDatabase.ImportAsset(imagePath, ImportAssetOptions.ForceSynchronousImport); }
                throw;
            }
            finally
            {
                if (editable) PrefabUtility.UnloadPrefabContents(editable);
                UnityEngine.Object.DestroyImmediate(display);
            }
        }

        private static bool UpdatePixels(Texture2D display, Texture2D canvas, int detail, bool keepOriginal)
        {
            var paint = canvas.GetPixels32();
            var high = display.GetPixels32();
            bool changed = false;
            int width = canvas.width, height = canvas.height, stride = display.width;
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                var color = paint[y * width + x];
                int first = y * detail * stride + x * detail;
                bool keep = keepOriginal && (high[first].a != 0 || color.a != 0 &&
                    MatchesOriginalBlock(high, first, stride, detail, color));
                for (int dy = 0; dy < detail; dy++)
                for (int dx = 0; dx < detail; dx++)
                {
                    int index = first + dy * stride + dx;
                    var old = high[index];
                    if (old.a == color.a && (color.a == 0 || keep || old.Equals(color))) continue;
                    // Keep the artist's subpixels at their native resolution when erasing or retaining ground.
                    if (keep || color.a == 0) { old.a = color.a; high[index] = old; }
                    else high[index] = color;
                    changed = true;
                }
            }
            if (changed) { display.SetPixels32(high); display.Apply(false); }
            return changed;
        }

        // Erasing keeps the original RGB beneath zero alpha. Painting that cell back restores all
        // high-resolution subpixels when their average matches the embedded low-resolution original.
        private static bool MatchesOriginalBlock(Color32[] high, int first, int stride, int detail, Color32 swatch)
        {
            int r = 0, g = 0, b = 0, count = detail * detail;
            for (int y = 0; y < detail; y++)
            for (int x = 0; x < detail; x++)
            {
                var sample = high[first + y * stride + x];
                r += sample.r; g += sample.g; b += sample.b;
            }
            return Mathf.Abs(r / (float)count - swatch.r) <= 1f &&
                   Mathf.Abs(g / (float)count - swatch.g) <= 1f &&
                   Mathf.Abs(b / (float)count - swatch.b) <= 1f;
        }

        private static bool UpdatePaths(PolygonCollider2D source, IList<RectInt> rectangles, int width, int height, float ppu)
        {
            var center = new Vector2(width * .5f, height * .5f);
            bool changed = source.pathCount != rectangles.Count;
            if (changed) source.pathCount = rectangles.Count;
            for (int i = 0; i < rectangles.Count; i++)
            {
                var r = rectangles[i];
                var vertices = new[] { (new Vector2(r.xMin, r.yMin) - center) / ppu, (new Vector2(r.xMax, r.yMin) - center) / ppu,
                    (new Vector2(r.xMax, r.yMax) - center) / ppu, (new Vector2(r.xMin, r.yMax) - center) / ppu };
                var old = source.GetPath(i);
                if (old.Length == 4 && old[0] == vertices[0] && old[1] == vertices[1] && old[2] == vertices[2] && old[3] == vertices[3]) continue;
                source.SetPath(i, vertices);
                changed = true;
            }
            return changed;
        }

        public static void FillExposedGround(int width, int height, byte[] mask, Color32[] colors, Color32[] original)
        {
            int count = checked(width * height);
            if (width <= 0 || height <= 0 || mask == null || colors == null || original == null ||
                mask.Length != count || colors.Length != count || original.Length != count)
                throw new System.ArgumentException("Ground image and mask dimensions must match.");

            // Transparent source columns borrow from the nearest column of the original painting.
            var nearestColumn = new int[width];
            int left = -1;
            for (int x = 0; x < width; x++)
            {
                for (int i = x; i < count; i += width)
                {
                    if (original[i].a == 0) continue;
                    left = x;
                    break;
                }
                nearestColumn[x] = left;
            }
            if (left < 0) return;
            int right = left;
            for (int x = width - 1; x >= 0; x--)
            {
                if (nearestColumn[x] == x) right = x;
                else if (nearestColumn[x] < 0 || System.Math.Abs(right - x) < x - nearestColumn[x])
                    nearestColumn[x] = right;
            }

            // Unity's GetPixels32 starts on the bottom row. Build the vertical spans of the donor
            // column. A newly painted shelf samples from its own top, preserving the original cap.
            var bottoms = new int[height];
            var tops = new int[height];
            int previousDonor = -1;
            int spans = 0;
            for (int x = 0; x < width; x++)
            {
                int donor = nearestColumn[x];
                if (donor != previousDonor)
                {
                    spans = 0;
                    for (int y = 0; y < height; y++)
                    {
                        if (original[y * width + donor].a == 0) continue;
                        int bottom = y;
                        while (y + 1 < height && original[(y + 1) * width + donor].a != 0) y++;
                        bottoms[spans] = bottom;
                        tops[spans++] = y;
                    }
                    previousDonor = donor;
                }

                int span = spans - 1;
                int surface = height - 1;
                for (int y = height - 1; y >= 0; y--)
                {
                    int index = y * width + x;
                    if (mask[index] == 0) continue;
                    if (y == height - 1 || mask[index + width] == 0)
                    {
                        surface = y;
                        while (span > 0 && System.Math.Abs(tops[span - 1] - surface) < System.Math.Abs(tops[span] - surface))
                            span--;
                    }
                    if (colors[index].a != 0) continue;
                    int sampleY = System.Math.Max(bottoms[span], tops[span] - (surface - y));
                    Color32 sample = original[sampleY * width + donor];
                    sample.a = mask[index];
                    colors[index] = sample;
                }
            }
        }
    }
}