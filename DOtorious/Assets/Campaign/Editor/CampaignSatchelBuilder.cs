using System.IO;
using JYW.Game.EventPlay;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Dotorious.Campaign
{
    public static class CampaignSatchelBuilder
    {
        private const string Folder = "Assets/Resources/Campaign";
        private const string PrefabPath = Folder + "/Satchel.prefab";
        private const string EconomyPath = Folder + "/Economy.asset";
        private static readonly Color32 Ink = new Color32(32, 31, 28, 255);
        private static readonly Color32 Umber = new Color32(54, 47, 39, 255);
        private static readonly Color32 Paper = new Color32(245, 233, 203, 255);
        private static readonly Color32 Dim = new Color32(197, 192, 163, 255);
        private static readonly Color32 Amber = new Color32(236, 190, 112, 255);

        public static void Attach(CampaignGameEvent run, Canvas canvas)
        {
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Resources", "Campaign");
            var data = AssetDatabase.LoadAssetAtPath<CampaignEconomy>(EconomyPath);
            if (!data)
            {
                data = ScriptableObject.CreateInstance<CampaignEconomy>();
                AssetDatabase.CreateAsset(data, EconomyPath);
            }
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (!prefab) prefab = MakePrefab();
            if (!canvas.transform.Find(run.satchelName))
            {
                var instance=(GameObject)PrefabUtility.InstantiatePrefab(prefab,canvas.transform);
                instance.name=run.satchelName; Stretch((RectTransform)instance.transform);
            }
            run.economy=data;
            run.economySetup=EnsureEconomyEvent(data);
            run.inventoryIcons=ReadIcons();
            EditorUtility.SetDirty(run);
        }

        private static Sprite[] ReadIcons()
        {
            string[] names={"Cap","Belt","Bracers","Necklace","BerryTonic","AmberSap","SwiftDew","Gold"};
            return System.Array.ConvertAll(names,n=>AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Resources/Art/Campaign/Inventory/"+n+".png"));
        }

        private static EventSO EnsureEconomyEvent(CampaignEconomy catalog)
        {
            const string parent = "Assets/Campaign/Authoring";
            const string path = parent + "/CampaignEconomy.asset";
            var existing = AssetDatabase.LoadAssetAtPath<EventSO>(path);
            if (existing) return existing;
            if (!AssetDatabase.IsValidFolder(parent)) AssetDatabase.CreateFolder("Assets/Campaign","Authoring");
            var source = Object.Instantiate(catalog);
            var cue = ScriptableObject.CreateInstance<EventSO>();
            try
            {
                cue.UseCondition = false;
                cue.ConditionSteps = new[] { new EventSO.EventStep {
                    Flags = new EventSO.EventStepFlags { IsSetGlobals = true },
                    SetGlobals = new EventSO.SetValueData { SetValues = source.DefaultRules() }
                }};
                AssetDatabase.CreateAsset(cue,path);
            }
            finally { Object.DestroyImmediate(source); }
            return cue;
        }

        public static void BakeEconomyEvent()
        {
            var rules=AssetDatabase.LoadAssetAtPath<CampaignGameEvent>(Folder+"/Journey.asset");
            if(!rules) return;
            rules.economySetup=EnsureEconomyEvent(rules.economy);
            EditorUtility.SetDirty(rules);
            AssetDatabase.SaveAssets();
        }

        public static void BakeKeyboardUI()
        {
            var root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                new AllinOneManager.CampaignSatchelView(root.transform,ReadIcons()).UseKeyboard();
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        private sealed class DraftView
        {
            public Button open,close; public GameObject modal,hud;
            public Text summary,help,status,toast,quickBar;
            public Button[] tabs,cards; public Image[] cardIcons;
            public Text[] cardNames,cardDetails; public Sprite[] icons;
        }
        private static GameObject MakePrefab()
        {
            var root = new GameObject("도토리의 가방", typeof(RectTransform));
            try
            {
                var font = AssetDatabase.LoadAssetAtPath<Font>("Assets/Resources/Fonts/PF스타더스트.ttf");
                if (!font) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                var rt = (RectTransform)root.transform;
                Stretch(rt);
                var v = new DraftView();
                string[] iconNames = { "Cap", "Belt", "Bracers", "Necklace", "BerryTonic", "AmberSap", "SwiftDew", "Gold" };
                v.icons = new Sprite[iconNames.Length];
                for (int i = 0; i < iconNames.Length; i++)
                {
                    string path = "Assets/Resources/Art/Campaign/Inventory/" + iconNames[i] + ".png";
                    v.icons[i] = AssetDatabase.LoadAssetAtPath<Sprite>(path);
                    if (!v.icons[i]) throw new FileNotFoundException("가방 아이콘을 찾을 수 없습니다.",path);
                }
                var hud = Node("빠른 슬롯",rt);
                Stretch(hud); v.hud = hud.gameObject;
                var bar = Box("소지품",hud,new Color32(31,28,24,230));
                Place(bar,.5f,0,-426,71,682,45);
                v.quickBar = Label("슬롯과 수량",bar,font,18,Paper,TextAnchor.MiddleCenter);
                Stretch(v.quickBar.rectTransform);
                var open = Button("가방 열기",hud,font,"가방   [ I ]",18);
                Place((RectTransform)open.transform,.5f,0,267,71,154,45); v.open=open;
                v.toast=Label("전리품",hud,font,18,Amber,TextAnchor.MiddleCenter);
                Place(v.toast.rectTransform,.5f,0,-500,163,1000,38);
                var shield=Box("가방 화면",rt,new Color32(16,15,16,192));
                Stretch(shield);shield.GetComponent<Image>().raycastTarget=true;v.modal=shield.gameObject;
                var panel=Box("가방",shield,Ink);
                Place(panel,.5f,.5f,-472,300,944,600);
                var stripe=Box("상단 선",panel,new Color32(162,123,62,255));
                Place(stripe,0,1,0,0,944,4);
                var title=Label("가방 제목",panel,font,34,Paper);
                Place(title.rectTransform,0,1,28,-20,340,52);title.text="도토리의 가방";
                var close=Button("가방 닫기",panel,font,"닫기    ×",17);
                Place((RectTransform)close.transform,0,1,815,-25,99,36);v.close=close;
                v.summary=Label("여정 수치",panel,font,19,Amber);
                Place(v.summary.rectTransform,0,1,30,-79,878,30);
                string[] tabs={"장비","성장","기술","소모품","상점"};
                v.tabs=new Button[tabs.Length];
                for(int i=0;i<tabs.Length;i++)
                {
                    v.tabs[i]=Button(tabs[i],panel,font,tabs[i],19);
                    Place((RectTransform)v.tabs[i].transform,0,1,28+i*179,-125,167,42);
                }
                v.help=Label("사용 안내",panel,font,17,Dim);
                Place(v.help.rectTransform,0,1,30,-175,885,46);
                v.cards=new Button[8];v.cardIcons=new Image[8];v.cardNames=new Text[8];v.cardDetails=new Text[8];
                for(int i=0;i<8;i++)
                {
                    var card=Box("항목 "+(i+1),panel,Umber);
                    Place(card,0,1,28+(i/4)*448,-225-(i%4)*76,437,66);
                    var btn=card.gameObject.AddComponent<Button>();btn.targetGraphic=card.GetComponent<Image>();
                    card.GetComponent<Image>().raycastTarget=true;v.cards[i]=btn;
                    var icon=Node("그림",card).gameObject.AddComponent<Image>();
                    Place(icon.rectTransform,0,1,10,-5,54,54);icon.preserveAspect=true;icon.raycastTarget=false;v.cardIcons[i]=icon;
                    var name=Label("항목 이름",card,font,21,Paper);
                    Place(name.rectTransform,0,1,76,-5,350,30);v.cardNames[i]=name;
                    var details=Label("효과와 가격",card,font,16,Dim);
                    Place(details.rectTransform,0,1,76,-34,350,26);v.cardDetails[i]=details;
                }
                v.status=Label("결과",panel,font,17,Amber,TextAnchor.MiddleCenter);
                Place(v.status.rectTransform,0,1,28,-542,885,40);
                shield.gameObject.SetActive(false);
                new AllinOneManager.CampaignSatchelView(root.transform,v.icons).UseKeyboard();
                return PrefabUtility.SaveAsPrefabAsset(root,PrefabPath);
            }
            finally { Object.DestroyImmediate(root); }
        }
        private static RectTransform Node(string name, Transform parent)
        {
            var rt=(RectTransform)new GameObject(name,typeof(RectTransform)).transform;
            rt.SetParent(parent,false);
            return rt;
        }
        private static RectTransform Box(string name, Transform parent, Color32 color)
        {
            var rt=Node(name,parent);var image=rt.gameObject.AddComponent<Image>();
            image.color=color;image.raycastTarget=false;
            return rt;
        }
        private static Text Label(string name, Transform parent, Font font, int size, Color32 color, TextAnchor align=TextAnchor.MiddleLeft)
        {
            var text=Node(name,parent).gameObject.AddComponent<Text>();
            text.font=font;text.fontSize=size;text.color=color;text.alignment=align;
            text.horizontalOverflow=HorizontalWrapMode.Wrap;text.verticalOverflow=VerticalWrapMode.Truncate;
            text.raycastTarget=false;return text;
        }
        private static Button Button(string name, Transform parent, Font font,string caption,int size)
        {
            var rt=Box(name,parent,Umber);
            var button=rt.gameObject.AddComponent<Button>();button.targetGraphic=rt.GetComponent<Image>();
            rt.GetComponent<Image>().raycastTarget=true;
            var label=Label("내용",rt,font,size,Paper,TextAnchor.MiddleCenter);Stretch(label.rectTransform);label.text=caption;
            return button;
        }
        private static void Place(RectTransform rt,float ax,float ay,float x,float y,float w,float h)
        {
            rt.anchorMin=rt.anchorMax=new Vector2(ax,ay);rt.pivot=new Vector2(0,1);
            rt.anchoredPosition=new Vector2(x,y);rt.sizeDelta=new Vector2(w,h);
        }
        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin=Vector2.zero;rt.anchorMax=Vector2.one;rt.offsetMin=rt.offsetMax=Vector2.zero;
        }
    }
}
