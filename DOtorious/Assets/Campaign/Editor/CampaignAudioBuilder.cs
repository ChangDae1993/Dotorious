using System.IO;
using UnityEditor;
using UnityEngine;

namespace Dotorious.Campaign.Editor
{
    public static class CampaignAudioBuilder
    {
        public static void Bake()
        {
            BakeTell();
            CampaignPauseBuilder.Bake();
        }

        private static void BakeTell()
        {
            const string path = "Assets/Resources/CampaignAudio/StrikeTell.prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(path)) return;
            var go = new GameObject("공격 예고",typeof(LineRenderer));
            try
            {
                var line=go.GetComponent<LineRenderer>();line.useWorldSpace=false;line.sortingOrder=18;
                line.sharedMaterial=AssetDatabase.GetBuiltinExtraResource<Material>("Sprites-Default.mat");
                line.startWidth=.075f;line.endWidth=.032f;line.numCornerVertices=3;line.numCapVertices=3;
                line.positionCount=4;line.SetPositions(new[]{new Vector3(-.16f,.02f,0),new Vector3(.28f,.02f,0),new Vector3(.12f,.16f,0),new Vector3(.28f,.02f,0)});
                line.enabled=false;
                PrefabUtility.SaveAsPrefabAsset(go,path);
            }
            finally { Object.DestroyImmediate(go); }
        }

    }
}
