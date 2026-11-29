using System.Collections.Generic;
using JYW.Game.EventPlay;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Dotorious.Campaign.Editor
{
    public static class CampaignCameraBuilder
    {
        private const string RigPath="Assets/Campaign/UI/CampaignCameraFeel.prefab";
        private const string SetupPath="Assets/Campaign/Authoring/CameraFeelSetup.asset";

        public static void Attach(Transform parent, CampaignGameEvent rules)
        {
            var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(RigPath);
            if(!prefab)prefab=CreateRig();
            if(!parent.Find(rules.cameraRigName))
            {
                var instance=(GameObject)PrefabUtility.InstantiatePrefab(prefab,parent);
                instance.name=rules.cameraRigName;
            }
            rules.cameraSetup=AssetDatabase.LoadAssetAtPath<EventSO>(SetupPath);
            EditorUtility.SetDirty(rules);
        }

        private static GameObject CreateRig()
        {
            var root=new GameObject("CampaignCameraFeel");
            try
            {
                var layer=new GameObject("속도선",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler),typeof(CanvasGroup));
                layer.transform.SetParent(root.transform,false);
                var canvas=layer.GetComponent<Canvas>();
                canvas.renderMode=RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder=-1;
                var scaler=layer.GetComponent<CanvasScaler>();
                scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution=new Vector2(1280,720);
                scaler.matchWidthOrHeight=.5f;
                var speedLines=layer.GetComponent<CanvasGroup>();
                speedLines.alpha=0;
                speedLines.blocksRaycasts=false;
                speedLines.interactable=false;
                for(int side=0;side<2;side++)
                {
                    for(int line=0;line<4;line++)
                    {
                        var go=new GameObject("속도선 "+(side*4+line+1),typeof(RectTransform),typeof(CanvasRenderer),typeof(Image));
                        var rect=go.GetComponent<RectTransform>();
                        rect.SetParent(layer.transform,false);
                        rect.anchorMin=rect.anchorMax=new Vector2(side,line==0 ? .22f : line==1 ? .34f : line==2 ? .72f : .81f);
                        rect.pivot=new Vector2(0,.5f);
                        rect.sizeDelta=new Vector2(line%2==0 ? 136:89,line%3==0 ? 6 : 4);
                        rect.anchoredPosition=new Vector2((side==0?1:-1)*(line%2==0 ? -9:13),0);
                        rect.localScale=new Vector3(side==0?1:-1, line<2?-1:1,1);
                        var stroke=go.GetComponent<Image>();
                        stroke.color=new Color(.98f,.91f,.74f,.68f);
                        stroke.raycastTarget=false;
                        stroke.sprite=AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Campaign/UI/SpeedStroke.png");
                    }
                }
                return PrefabUtility.SaveAsPrefabAsset(root,RigPath);
            }
            finally {Object.DestroyImmediate(root);}
        }

        [MenuItem("Tools/Dotorious/Apply Campaign Combat Camera")]
        public static void Bake()
        {
            const string path="Assets/Scenes/AcornCampaign.unity";
            var scene=SceneManager.GetSceneByPath(path);
            bool opened=!scene.isLoaded;
            if(opened)scene=EditorSceneManager.OpenScene(path,OpenSceneMode.Additive);
            try
            {
                foreach(var root in scene.GetRootGameObjects())
                {
                    var rules=AssetDatabase.LoadAssetAtPath<CampaignGameEvent>("Assets/Resources/Campaign/Journey.asset");
                    if(!rules || root.name!=rules.rootName)continue;
                    Attach(root.transform,rules);
                    EditorSceneManager.SaveScene(scene);
                    AssetDatabase.SaveAssets();
                    return;
                }
                throw new System.InvalidOperationException("Campaign root missing from "+path);
            }
            finally {if(opened)EditorSceneManager.CloseScene(scene,true);}
        }
    }
}