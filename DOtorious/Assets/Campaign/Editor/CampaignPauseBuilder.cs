using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Dotorious.Campaign.Editor
{
    public static class CampaignPauseBuilder
    {
        public static void Bake()
        {
            const string path = "Assets/Resources/Campaign/UI/PauseMenu.prefab";
            if(AssetDatabase.LoadAssetAtPath<GameObject>(path))return;
            System.IO.Directory.CreateDirectory("Assets/Resources/Campaign/UI");
            AssetDatabase.Refresh();
            var root=new GameObject("일시 정지",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
            try
            {
                var canvas=root.GetComponent<Canvas>();canvas.renderMode=RenderMode.ScreenSpaceOverlay;canvas.sortingOrder=290;
                var scaler=root.GetComponent<CanvasScaler>();scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;scaler.referenceResolution=new Vector2(1280,720);scaler.matchWidthOrHeight=.5f;
                var dim=new GameObject("메뉴 배경",typeof(RectTransform),typeof(Image));dim.transform.SetParent(root.transform,false);
                var rect=dim.GetComponent<RectTransform>();rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.offsetMin=rect.offsetMax=Vector2.zero;
                dim.GetComponent<Image>().color=new Color(.036f,.06f,.08f,.86f);
                var font=AssetDatabase.LoadAssetAtPath<Font>("Assets/Resources/Fonts/PF스타더스트.ttf");
                Caption(dim.transform,"일시 정지",96,42,font);
                Button(dim.transform,"계속하기",12,font);Button(dim.transform,"타이틀로",-55,font);
                dim.SetActive(false);PrefabUtility.SaveAsPrefabAsset(root,path);
            }
            finally {Object.DestroyImmediate(root);}
        }
        private static Text Caption(Transform parent,string label,float y,int size,Font font)
        {
            var t=new GameObject(label,typeof(RectTransform),typeof(Text));t.transform.SetParent(parent,false);
            var r=t.GetComponent<RectTransform>();r.sizeDelta=new Vector2(350,52);r.anchoredPosition=new Vector2(0,y);
            var text=t.GetComponent<Text>();text.font=font;text.text=label;text.fontSize=size;text.alignment=TextAnchor.MiddleCenter;
            text.color=new Color(1,.94f,.81f);text.raycastTarget=false;return text;
        }
        private static Button Button(Transform parent,string label,float y,Font font)
        {
            var obj=new GameObject(label,typeof(RectTransform),typeof(Image),typeof(Button));obj.transform.SetParent(parent,false);
            var r=obj.GetComponent<RectTransform>();r.sizeDelta=new Vector2(324,52);r.anchoredPosition=new Vector2(0,y);
            var img=obj.GetComponent<Image>();img.color=Color.white;var b=obj.GetComponent<Button>();b.targetGraphic=img;
            var colors=b.colors;colors.normalColor=new Color(.16f,.20f,.23f);colors.selectedColor=colors.highlightedColor=new Color(.40f,.34f,.21f);b.colors=colors;
            Caption(obj.transform,label,0,25,font);
            return b;
        }
    }
}
