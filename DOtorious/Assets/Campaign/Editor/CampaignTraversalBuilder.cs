using System.IO;
using System.IO.Compression;
using System.Text;
using JYW.Game.ObjectMaker.Editor;
using UnityEditor;
using UnityEngine;

namespace Dotorious.Campaign.Editor
{
    public static class CampaignTraversalBuilder
    {
        // Retain authored terrain, GUIDs and copy/customization data while opening the headroom at the ascent gap.
        public static void Bake()
        {
            const string draft="Assets/Campaign/Maps/Drafts/Acorn_5_3.mapdraft";
            const string folder="Assets/GeneratedMaps/Campaign/Acorn_5_3/";
            if(!File.Exists(draft))return;
            MapPaintDocument doc;
            using(var file=File.OpenRead(draft))
            using(var gzip=new GZipStream(file,CompressionMode.Decompress))
            using(var reader=new StreamReader(gzip,Encoding.UTF8)) doc=JsonUtility.FromJson<MapPaintDocument>(reader.ReadToEnd());
            var image=doc.CreateTexture();
            try
            {
                var pixels=image.GetPixels32();
                bool changed=false;
                void Trim(int left,int right,int top)
                {
                    for(int y=top-8;y<top;y++)
                    for(int x=left;x<right;x++)
                    {
                        int i=y*doc.width+x;
                        if(doc.mask[i]==0 && pixels[i].a==0)continue;
                        doc.mask[i]=0; pixels[i]=new Color32(0,0,0,0); changed=true;
                    }
                }
                Trim(Mathf.CeilToInt(doc.width*.37f),Mathf.CeilToInt(doc.width*.47f),Mathf.RoundToInt(doc.pixelsPerUnit*3.75f));
                Trim(Mathf.FloorToInt(doc.width*.58f),Mathf.FloorToInt(doc.width*.70f),Mathf.RoundToInt(doc.pixelsPerUnit*4.1f));
                if(!changed)return;
                image.SetPixels32(pixels);image.Apply();doc.terrainPng=image.EncodeToPNG();
                var rects=MapSceneExporter.BuildCollisionRectangles(doc);
                const string prefab=folder+"Acorn_5_3.prefab";
                var root=PrefabUtility.LoadPrefabContents(prefab);
                try
                {
                    var source=root.GetComponent<PolygonCollider2D>();source.pathCount=rects.Count;
                    var origin=new Vector2(doc.width*.5f,doc.height*.5f);
                    for(int i=0;i<rects.Count;i++)
                    {
                        var r=rects[i];
                        source.SetPath(i,new[]{(new Vector2(r.xMin,r.yMin)-origin)/doc.pixelsPerUnit,
                            (new Vector2(r.xMax,r.yMin)-origin)/doc.pixelsPerUnit,(new Vector2(r.xMax,r.yMax)-origin)/doc.pixelsPerUnit,
                            (new Vector2(r.xMin,r.yMax)-origin)/doc.pixelsPerUnit});
                    }
                    root.GetComponent<CompositeCollider2D>().GenerateGeometry();
                    PrefabUtility.SaveAsPrefabAsset(root,prefab);
                }
                finally {PrefabUtility.UnloadPrefabContents(root);}
                File.WriteAllBytes(folder+"Terrain.png",doc.terrainPng);
                using(var file=File.Create(draft))
                using(var gzip=new GZipStream(file,System.IO.Compression.CompressionLevel.Optimal))
                using(var writer=new StreamWriter(gzip,new UTF8Encoding(false))) writer.Write(JsonUtility.ToJson(doc));
                AssetDatabase.ImportAsset(draft);
                AssetDatabase.ImportAsset(folder+"Terrain.png",ImportAssetOptions.ForceSynchronousImport);
                AssetDatabase.SaveAssets();
            }
            finally {Object.DestroyImmediate(image);}
        }
    }
}