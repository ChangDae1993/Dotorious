using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using JYW.Game.EventPlay;
using JYW.Game.ObjectMaker;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Dotorious.Campaign.Editor
{
    public static class CampaignMapBuilder
    {
        private const string Root="Assets/Campaign";
        private const string ScenePath="Assets/Scenes/AcornCampaign.unity";
        private static readonly string[] Scenery={"WinterPath","SummerRapids","AutumnCrossing","GearCitadel","AncientBasin"};
        private static Font font;

        [MenuItem("Tools/Dotorious/Build Acorn Campaign")]
        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Exit Play Mode to author the campaign.");
            foreach(var path in new[]{Root+"/Stages",Root+"/Motions",Root+"/Maps/Drafts",Root+"/UI"})
                Directory.CreateDirectory(path);
            AssetDatabase.Refresh();
            CampaignCreatures.Reset();
            CampaignAudioBuilder.Bake();
            var rooms=new List<CampaignStage>();
            CampaignStage other=null;
            try
            {
                foreach(var recipe in RoomRecipe.All)
                {
                    CampaignStage stage=MakeStage(recipe);rooms.Add(stage);
                    if(stage.number=="2-10")
                    {
                        other=StageAsset("2_10_Paralysis");
                        EditorUtility.CopySerialized(stage,other);
                        other.name="2_10_Paralysis";other.place="팔라로이드의 공터";
                        var alternative=CampaignCreatures.Make("Phalloid");
                        other.encounters=new[]{new CampaignEncounter{position=stage.encounters[0].position,prefab=alternative,enemy=(EnemySO)alternative.GetComponent<ObjectActor2D>().Definition}};
                        other.arrival=Story("C2_BossParalysis");other.victory=Story("C2_AfterParalysis");
                        EditorUtility.SetDirty(other);
                    }
                }
            }
            finally { CampaignTerrain.Finish(); }
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var go=new GameObject("도트의 여정");
            var run=Required<CampaignGameEvent>("Assets/Resources/Campaign/Journey.asset");
            run.stages=rooms.ToArray();run.paralysisStage=other;
            run.player=Required<PlayerSO>("Assets/Resources/2DObjectMaker/Definitions/AcornPlayer.asset");
            run.fork=Story("C2_Fork"); run.verdict=Story("BossVerdict");run.summitVerdict=Story("SummitVerdict");
            run.trueEnding=Story("C5_EndClear");run.darkEnding=Story("C5_EndDark");run.badEnding=Story("C5_EndBad");
            var camera=new GameObject("Main Camera",typeof(Camera),typeof(AudioListener));
            camera.tag="MainCamera";camera.transform.position=new Vector3(7,3.1f,-10);
            var worldCamera=camera.GetComponent<Camera>();
            worldCamera.orthographic=true;worldCamera.orthographicSize=4;
            worldCamera.clearFlags=CameraClearFlags.SolidColor;worldCamera.backgroundColor=new Color(.15f,.17f,.20f);
            font=Required<Font>("Assets/Resources/Fonts/PF스타더스트.ttf");
            var canvas=CreateHud();
            CampaignCameraBuilder.Attach(go.transform,run);
            CampaignSatchelBuilder.Attach(run,canvas);
            EditorUtility.SetDirty(run);
            var eventSystem=new GameObject("UI 입력",typeof(EventSystem),typeof(InputSystemUIInputModule));
            eventSystem.GetComponent<InputSystemUIInputModule>().AssignDefaultActions();
            if (!EditorSceneManager.SaveScene(scene,ScenePath))throw new IOException("Could not save campaign scene.");
            AssetDatabase.SaveAssets();
            Debug.Log("[AcornCampaign] Authored "+rooms.Count+" stages, two mushroom arenas, playable terrain, illustrator art, AI and EventSO references.");
        }

        private static CampaignStage MakeStage(RoomRecipe recipe)
        {
            string id=recipe.number.Replace('-','_');
            var stage=StageAsset(id);
            if (stage.bridgeCollapse || (stage.routeSection != null && stage.routeSection.enabled)) return stage;
            stage.number=recipe.number;stage.place=recipe.place;stage.width=recipe.width;
            int chapter=recipe.number[0]-'0',ordinal=int.Parse(recipe.number.Split('-')[1]);
            stage.role=recipe.number=="1-0"?StageRole.Retreat:recipe.number=="2-9"?StageRole.MushroomFork:recipe.number=="2-10"?StageRole.MushroomArena:recipe.number=="5-4"?StageRole.Summit:StageRole.Journey;
            stage.keepClueVisible=stage.IsSummit || recipe.number=="2-3" || recipe.number=="2-2" || recipe.number=="5-1" || recipe.number=="5-2";
            stage.clueHeight=stage.IsSummit?2f:recipe.number=="5-1"?2.6f:recipe.number=="1-8" || recipe.number=="2-2"?1.55f:1.05f;
            stage.chapter=chapter;stage.boss=recipe.boss;stage.awardsGloves=recipe.number=="1-6";stage.optionalClue=recipe.number=="1-8" || recipe.number=="1-3" || recipe.number=="2-2";
            stage.terrain=CampaignTerrain.Make(recipe,chapter,out stage.terrainHeight);
            string sceneArt=Scenery[chapter-1];
            if(chapter==2 && ordinal>=4)sceneArt="SporeHollow";
            if(chapter==3 && ordinal>=4)sceneArt="NightMarket";
            if(recipe.number=="5-1")sceneArt="PrisonCell";
            if(recipe.number=="5-4")sceneArt="TwilightSummit";
            stage.backdrop=Required<Sprite>("Assets/Resources/Art/Campaign/Scenery/"+sceneArt+".png");
            stage.start=Standing(recipe,1.5f,1);
            stage.exit=Standing(recipe,stage.width-1.5f,1.13f);
            stage.clueName=recipe.clueName;
            stage.clueSprite=recipe.clue=="Santorini"?Required<Sprite>("Assets/Resources/Art/CampaignCast/Santorini.png"):WorldSprite(recipe.clue);
            stage.gateSprite=WorldSprite("Gate");
            stage.clue=Standing(recipe,stage.width*(stage.IsSummit ? .70f : .57f),stage.IsSummit ? .03f : .63f);
            stage.arrival=string.IsNullOrEmpty(recipe.clue) || recipe.number=="1-8" ? Story(recipe.cue) : null;
            stage.investigation=recipe.number=="1-8"?Story("C1_8Talk"):stage.clueSprite?Story(recipe.cue):null;
            stage.victory=Story(recipe.after);
            var ids=recipe.enemies.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
            stage.encounters=new CampaignEncounter[ids.Length];
            for(int i=0;i<ids.Length;i++)
            {
                var prefab=CampaignCreatures.Make(ids[i]); var actor=prefab.GetComponent<ObjectActor2D>();
                float t=ids.Length==1?.66f:Mathf.Lerp(.28f,.81f,i/(float)(ids.Length-1));
                float x=stage.width*t;
                // Alternate sentries on upper walkways where a directly reachable ledge is available.
                bool upper=!recipe.boss && i==1 && ordinal%2==0;
                var pos=Standing(recipe,x,((CapsuleCollider2D)actor.BodyCollider).size.y*.5f+.08f,upper);
                stage.encounters[i]=new CampaignEncounter{prefab=prefab,enemy=(EnemySO)actor.Definition,special=CampaignEncounterAuthoring.Rules(ids[i]),position=pos};
            }
            stage.decor=Decor(recipe,chapter,ordinal);
            EditorUtility.SetDirty(stage);
            return stage;
        }
        private static CampaignDecoration[] Decor(RoomRecipe recipe,int chapter,int ordinal)
        {
            string[,] art={{"Sign","Lantern","Shard"},{"SporeScout","Lantern","MossScout"},{"Satchel","Lantern","Sign"},{"Chain","Lantern","Shard"},{"Stone","Chain","Sapling"}};
            var list=new List<CampaignDecoration>();
            for(int i=0;i<3;i++)
            {
                float x=recipe.width*(.16f+i*.31f);int col=(ordinal+i)%3;
                var sprite=WorldSprite(art[chapter-1,col]);float size=i==1?.68f:.85f;
                list.Add(new CampaignDecoration{sprite=sprite,scale=size,position=Standing(recipe,x,sprite.bounds.extents.y*size-.08f)});
            }
            if (recipe.number=="3-5")
            {
                var sprite=WorldSprite("SproutStatue");
                float x=recipe.width*.57f-1.7f;float scale=1.65f/sprite.bounds.size.y;
                list.Add(new CampaignDecoration{sprite=sprite,scale=scale,position=Standing(recipe,x,-sprite.bounds.min.y*scale)});
            }
            return list.ToArray();
        }
        private static Vector2 Standing(RoomRecipe room,float x,float clearance,bool platforms=false)
        {
            float y=room.HeightAt(x,platforms);
            if(y<0) { do {x-=.15f;y=room.HeightAt(x,platforms);}while(y<0 && x>0); }
            return new Vector2(x,y+clearance);
        }
        private static CampaignStage StageAsset(string id)
        {
            string path=Root+"/Stages/"+id+".asset";var a=AssetDatabase.LoadAssetAtPath<CampaignStage>(path);
            if(!a){a=ScriptableObject.CreateInstance<CampaignStage>();AssetDatabase.CreateAsset(a,path);}
            return a;
        }
        private static EventSO Story(string name) => string.IsNullOrEmpty(name)?null:Required<EventSO>("Assets/Resources/EventSO/Campaign/"+name+".asset");
        private static Sprite WorldSprite(string name) => string.IsNullOrEmpty(name)?null:Required<Sprite>("Assets/Resources/Art/Campaign/Objects/"+name+".png");
        private static T Required<T>(string path) where T:UnityEngine.Object
        {
            var asset=AssetDatabase.LoadAssetAtPath<T>(path);
            if(!asset)throw new FileNotFoundException("Campaign content is missing: "+path);
            return asset;
        }

        private static Canvas CreateHud()
        {
            var root=new GameObject("Campaign HUD",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
            var canvas=root.GetComponent<Canvas>();canvas.renderMode=RenderMode.ScreenSpaceOverlay;canvas.sortingOrder=1;
            var scaler=root.GetComponent<CanvasScaler>();scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution=new Vector2(1600,900);scaler.matchWidthOrHeight=.5f;
            var left=Panel("Status",root.transform,new Vector2(0,1),new Vector2(0,1),new Vector2(26,-25),new Vector2(338,102),new Color(.09f,.095f,.08f,.85f));
            Label("Place",left.transform,new Vector2(15,-11),new Vector2(310,34),25,TextAnchor.MiddleLeft);
            Label("Health",left.transform,new Vector2(15,-45),new Vector2(250,25),17,TextAnchor.MiddleLeft);
            var track=Panel("Health track",left.transform,new Vector2(0,1),new Vector2(0,1),new Vector2(15,-78),new Vector2(305,7),new Color(.29f,.25f,.20f,1));
            Panel("Fill",track.transform,new Vector2(0,1),new Vector2(0,1),Vector2.zero,new Vector2(305,7),new Color(.70f,.83f,.45f,1));
            var objective=Panel("Encounter",root.transform,new Vector2(1,1),new Vector2(1,1),new Vector2(-26,-25),new Vector2(290,46),new Color(.09f,.095f,.08f,.82f));
            Label("Condition",objective.transform,new Vector2(8,-4),new Vector2(274,38),20,TextAnchor.MiddleCenter);
            var prompt=Label("Action",root.transform,Vector2.zero,new Vector2(645,42),23,TextAnchor.MiddleCenter);
            Rect(prompt.rectTransform,new Vector2(.5f,0),new Vector2(.5f,0),new Vector2(0,104),new Vector2(645,42));prompt.gameObject.AddComponent<Shadow>();
            var end=Panel("Return",root.transform,new Vector2(.5f,.5f),new Vector2(.5f,.5f),new Vector2(0,-100),new Vector2(235,56),new Color(.17f,.20f,.14f,.95f));
            end.gameObject.AddComponent<Button>();end.GetComponent<Image>().raycastTarget=false;
            Label("Label",end.transform,new Vector2(0,0),new Vector2(235,56),23,TextAnchor.MiddleCenter).text="Z / X   제목으로";
            var asset=PrefabUtility.SaveAsPrefabAsset(root,Root+"/UI/CampaignHUD.prefab");
            UnityEngine.Object.DestroyImmediate(root);
            var hud=(GameObject)PrefabUtility.InstantiatePrefab(asset);
            hud.transform.Find("Return").gameObject.SetActive(false);
            return hud.GetComponent<Canvas>();
        }
        private static GameObject Panel(string name,Transform parent,Vector2 anchor,Vector2 pivot,Vector2 xy,Vector2 size,Color color)
        {
            var go=new GameObject(name,typeof(RectTransform),typeof(Image));go.transform.SetParent(parent,false);
            Rect((RectTransform)go.transform,anchor,pivot,xy,size);
            var image=go.GetComponent<Image>();image.color=color; image.raycastTarget=false;
            return go;
        }
        private static Text Label(string name,Transform parent,Vector2 xy,Vector2 size,int points,TextAnchor align)
        {
            var go=new GameObject(name,typeof(RectTransform),typeof(Text));go.transform.SetParent(parent,false);
            Rect((RectTransform)go.transform,new Vector2(0,1),new Vector2(0,1),xy,size);
            var label=go.GetComponent<Text>();label.font=font;label.fontSize=points;label.alignment=align;
            label.color=new Color(.98f,.94f,.81f);label.raycastTarget=false;
            return label;
        }
        private static void Rect(RectTransform rect,Vector2 anchor,Vector2 pivot,Vector2 xy,Vector2 size)
        { rect.anchorMin=rect.anchorMax=anchor;rect.pivot=pivot;rect.sizeDelta=size;rect.anchoredPosition=xy; }
    }
}
