using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using JYW.Game.ObjectMaker.Editor;
using UnityEditor;
using UnityEngine;

namespace Dotorious.Campaign.Editor
{
    public static class CampaignTerrain
    {
        private const string Drafts = "Assets/Campaign/Maps/Drafts/";
        private const string Output = "Assets/GeneratedMaps/Campaign";
        private const string AtlasPath = "Assets/Campaign/Editor/PaintedGroundAtlas.png";
        private const string PaintedSource = "Acorn Painted Ground";
        private const int Detail = 4;
        private static Texture2D atlas;
        private static Color32[] swatches;
        // Top-to-bottom row bounds in the original 1536 × 1024 painting.
        private static readonly int[] Surface = { 23, 185, 344, 515, 685, 855 };
        private static readonly int[] Base = { 172, 335, 508, 677, 843, 1019 };

        [InitializeOnLoadMethod]
        private static void ConnectFirstJourneyDrafts()
        {
            LinkedMapTerrain.Register("fd67c7a12926856fdc95c0e1ba5b2397", "20bceb76bd05f3744a5c51ded7b2ba73",
                "1f688401e91d5efe047df4b976b926c7", "583e898bdd2dd04f18b2b5ea42bda6cc57796c6ca8a2bbdd3c7948968294ff19");
            LinkedMapTerrain.Register("f1a4007ed4ef050c663b9d8b5068b955", "55be0ea569def4b41ab7ecf9b2b9d5bd",
                "d9f02cff9628b175fe87906a16942126", "ffac8f3078872e7107552b31065cbb1b49e8ee601460c270acb2c59775c3f0f2");
        }

        internal static void Finish()
        {
            if (atlas) UnityEngine.Object.DestroyImmediate(atlas);
            atlas = null;
            swatches = null;
        }

        [MenuItem("Tools/Dotorious/Paint Campaign Terrain")]
        public static void Bake()
        {
            int count = 0;
            try
            {
                foreach (var room in RoomRecipe.All)
                {
                    var slug = Slug(room);
                    var path = Drafts + slug + ".mapdraft";
                    if (!File.Exists(path)) continue;
                    var doc = Read(path);
                    // A new source explicitly selected in AllinOne belongs to the map artist.
                    if (doc.terrainSourceName != "SeasonalTerrainAtlas") continue;
                    string spritePath = Output + "/" + slug + "/Terrain.png";
                    PaintAndSave(room, doc, path, spritePath);
                    count++;
                }
                AssetDatabase.SaveAssets();
                Debug.Log("[AcornCampaign] Painted " + count + " existing native map drafts and terrain sprites.");
            }
            finally { Finish(); }
        }

        internal static GameObject Make(RoomRecipe room, int chapter, out float worldHeight)
        {
            string slug = Slug(room);
            string path = Drafts + slug + ".mapdraft";
            string folder = Output + "/" + slug;
            Directory.CreateDirectory(Drafts);
            bool exists = File.Exists(path);
            var doc = exists ? Read(path) : CreateMask(room, slug);
            doc.EnsureValid();
            worldHeight = doc.height / doc.pixelsPerUnit;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(folder + "/" + slug + ".prefab");
            if (!exists || doc.terrainSourceName == "SeasonalTerrainAtlas")
            {
                if (!prefab)
                {
                    // Bootstrap the native exporter before assigning the full-resolution display sprite.
                    var paint = Render(room, doc, out var display);
                    doc.terrainPng = paint;
                    doc.terrainSourceName = PaintedSource;
                    var result = MapSceneExporter.Export(doc, Output);
                    prefab = AssetDatabase.LoadAssetAtPath<GameObject>(result.PrefabPath);
                    SaveSprite(doc, result.TexturePath, display);
                    SaveDraft(doc, path);
                }
                else PaintAndSave(room, doc, path, folder + "/Terrain.png");
            }
            else if (!prefab)
            {
                var result = MapSceneExporter.Export(doc, Output);
                prefab = AssetDatabase.LoadAssetAtPath<GameObject>(result.PrefabPath);
            }
            if (!prefab) throw new IOException("Could not export " + slug);
            return prefab;
        }

        private static string Slug(RoomRecipe room) => "Acorn_" + room.number.Replace('-', '_');

        private static MapPaintDocument Read(string path)
        {
            using (var file = File.OpenRead(path))
            using (var zip = new GZipStream(file, CompressionMode.Decompress))
            using (var reader = new StreamReader(zip, Encoding.UTF8))
                return JsonUtility.FromJson<MapPaintDocument>(reader.ReadToEnd());
        }

        private static void SaveDraft(MapPaintDocument doc, string path)
        {
            WriteAsset(path, temporary =>
            {
                using (var file = File.Create(temporary))
                using (var zip = new GZipStream(file, System.IO.Compression.CompressionLevel.Optimal))
                using (var writer = new StreamWriter(zip, new UTF8Encoding(false)))
                    writer.Write(JsonUtility.ToJson(doc));
            });
            AssetDatabase.ImportAsset(path);
        }

        private static void PaintAndSave(RoomRecipe room, MapPaintDocument doc, string path, string spritePath)
        {
            if (!File.Exists(spritePath)) throw new FileNotFoundException("Missing native map terrain", spritePath);
            doc.EnsureValid();
            doc.terrainPng = Render(room, doc, out var display);
            doc.terrainSourceName = PaintedSource;
            SaveSprite(doc, spritePath, display);
            SaveDraft(doc, path);
        }

        private static void WriteAsset(string path, Action<string> write)
        {
            // A failed encode or interrupted import leaves the previous native asset available for the next bake.
            string temporary = path + "." + Guid.NewGuid().ToString("N") + "~";
            try
            {
                write(temporary);
                if (!File.Exists(path)) File.Move(temporary, path);
                else
                {
                    try { File.Replace(temporary, path, null); }
                    catch (IOException)
                    {
                        // On Windows Unity may hold a read handle which allows writing but temporarily prevents renaming.
                        File.Copy(temporary, path, true);
                    }
                }
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        private static void SaveSprite(MapPaintDocument doc, string path, byte[] png)
        {
            WriteAsset(path, temporary => File.WriteAllBytes(temporary, png));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.spritePixelsPerUnit = doc.pixelsPerUnit * Detail;
            importer.filterMode = FilterMode.Bilinear;
            importer.SaveAndReimport();
        }

        private static MapPaintDocument CreateMask(RoomRecipe room, string slug)
        {
            const int ppu = 24;
            var doc = new MapPaintDocument { mapName = slug, width = room.width * ppu, height = 8 * ppu,
                pixelsPerUnit = ppu, brushDiameter = 12, textureMode = MapTextureMode.Stretch, tileScale = 1, alphaThreshold = 1 };
            doc.EnsureValid();
            void Draw(string geometry, bool floating)
            {
                foreach (var span in room.Segments(geometry))
                for (int n = 1; n < span.Length; n++)
                {
                    var a = span[n - 1] * ppu;
                    var b = span[n] * ppu;
                    for (int x = Mathf.Max(0, Mathf.FloorToInt(a.x)); x < Mathf.Min(doc.width, Mathf.CeilToInt(b.x)); x++)
                    {
                        int top = Mathf.RoundToInt(Mathf.Lerp(a.y, b.y, Mathf.InverseLerp(a.x, b.x, x + .5f)));
                        for (int y = floating ? Mathf.Max(0, top - 8) : 0; y < top; y++)
                            doc.mask[y * doc.width + x] = 255;
                    }
                }
            }
            Draw(room.floor, false);
            Draw(room.platforms, true);
            return doc;
        }

        private static byte[] Render(RoomRecipe room, MapPaintDocument doc, out byte[] display)
        {
            if (!atlas)
            {
                atlas = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!atlas.LoadImage(File.ReadAllBytes(AtlasPath))) throw new IOException("Invalid painted terrain atlas.");
                swatches = atlas.GetPixels32();
            }
            int row = room.number == "1-0" ? 0 : room.number[0] - '0';
            int ordinal = int.Parse(room.number.Substring(2));
            int width = doc.width * Detail, height = doc.height * Detail;
            int span = Base[row] - Surface[row];
            var ridges = new System.Collections.Generic.List<Vector2[]>(room.Segments(room.floor));
            ridges.AddRange(room.Segments(room.platforms));
            var colors = new Color32[width * height];
            var displayAlpha = new byte[colors.Length];
            var image = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                for (int x = 0; x < width; x++)
                {
                    int column = x / Detail;
                    float units = x / (doc.pixelsPerUnit * Detail);
                    int sx = 2 + Mathf.RoundToInt(Mathf.PingPong(units * 89f + ordinal * 157f + row * 51f, atlas.width - 5));
                    int y = height - 1;
                    while (y >= 0)
                    {
                        int index = (y / Detail) * doc.width + column;
                        bool occupied = doc.mask[index] > 0;
                        int top = y + 1;
                        while (y >= 0 && (doc.mask[(y / Detail) * doc.width + column] > 0) == occupied) y--;
                        int bottom = y + 1;
                        bool floating = bottom > 0 && occupied;
                        float paintTop = top;
                        if (occupied)
                        {
                            // The brush mask has 24 physical samples per unit. Paint across its original slope
                            // continuously so stone, roots and snow do not split into a separate column at every step.
                            float worldX = (x + .5f) / (doc.pixelsPerUnit * Detail);
                            foreach (var ridge in ridges)
                            for (int n = 1; n < ridge.Length; n++)
                            {
                                var a = ridge[n - 1];
                                var b = ridge[n];
                                if (a.y == b.y || worldX < a.x || worldX > b.x) continue;
                                float surface = Mathf.Lerp(a.y, b.y, Mathf.InverseLerp(a.x, b.x, worldX)) * doc.pixelsPerUnit * Detail;
                                if (Mathf.Abs(surface - top) <= .85f * Detail) paintTop = surface;
                            }
                        }
                        int paintedEnd = Mathf.Clamp(Mathf.CeilToInt(paintTop), bottom, height);
                        for (int py = bottom; py < Mathf.Max(top, paintedEnd); py++)
                        {
                            // Unpainted areas keep an opaque material beneath the stencil for later native brush edits.
                            float depth = Mathf.Max(0, paintTop - 1 - py);
                            float ratio = occupied ? (floating ? (depth + .5f) / (top - bottom) * .87f :
                                1f - Mathf.Exp(-depth / (doc.pixelsPerUnit * Detail * 1.03f))) : (depth % 93) / 101f;
                            int sourceY = Surface[row] + Mathf.Clamp(Mathf.RoundToInt(ratio * span), 0, span);
                            Color32 c = swatches[(atlas.height - 1 - sourceY) * atlas.width + sx];
                            if (row == 0 && depth < 20)
                            {
                                // The village path is packed earth. A few sheltered stretches retain a thin dusting.
                                float amount = Mathf.PerlinNoise(units * .54f + 3.1f, 5.32f);
                                float drift = Mathf.Max(0, (amount - .34f) * 38f);
                                float frost = Mathf.SmoothStep(0, 1, (drift - depth) * .26f) * .93f;
                                int iceRow = atlas.height - 1 - (Surface[1] + Mathf.RoundToInt(depth));
                                var snow = swatches[iceRow * atlas.width + sx];
                                c = Color32.Lerp(c, snow, frost);
                            }
                            // Light follows the painted lip; the cut face recedes into the shadow below.
                            float shadow = 1f - .19f * ratio;
                            if (floating) shadow -= .16f * Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.64f, .89f, ratio));
                            int luma = (c.r * 3 + c.g * 6 + c.b) / 10;
                            int pixel = py * width + x;
                            if (occupied)
                            {
                                int original = Mathf.Min(py, top - 1) / Detail * doc.width + column;
                                // Smooth only the drawn incline between unchanged native collision samples.
                                float coverage = Mathf.Clamp01(paintTop - py);
                                displayAlpha[pixel] = (byte)Mathf.RoundToInt(doc.mask[original] * coverage);
                            }
                            colors[pixel] = new Color32((byte)((c.r * .90f + luma * .10f) * shadow),
                                (byte)((c.g * .90f + luma * .10f) * shadow), (byte)((c.b * .90f + luma * .10f) * shadow), 255);
                        }
                    }
                }
                // Keep the editable source exactly as large as the native collision canvas.
                // Each texel is the centre sample of its four-times finer painted display surface.
                var draftPixels = new Color32[doc.mask.Length];
                for (int y = 0; y < doc.height; y++)
                for (int x = 0; x < doc.width; x++)
                    draftPixels[y * doc.width + x] = colors[(y * Detail + Detail / 2) * width + x * Detail + Detail / 2];
                var draftImage = new Texture2D(doc.width, doc.height, TextureFormat.RGBA32, false);
                byte[] source;
                try
                {
                    draftImage.SetPixels32(draftPixels);
                    draftImage.Apply();
                    source = draftImage.EncodeToPNG();
                }
                finally { UnityEngine.Object.DestroyImmediate(draftImage); }
                for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    byte a = displayAlpha[i];
                    if (a == 0) colors[i] = new Color32(0, 0, 0, 0);
                    else colors[i].a = a;
                }
                image.SetPixels32(colors);
                image.Apply();
                display = image.EncodeToPNG();
                return source;
            }
            finally { UnityEngine.Object.DestroyImmediate(image); }
        }
    }
}