using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Dotorious.StoryIntro.Editor
{
    public static partial class StoryIntroBuilder
    {
        public const string ScenePath = "Assets/StoryIntro/Scenes/" + StoryIntroEvents.SceneName + ".unity";
        private const string PixelPath = "Assets/StoryIntro/Art/IntroPixel.png";
        private static Sprite pixel;
        private static Font font;
        private static readonly Color Snow = R(211, 230, 232);
        private static readonly Color Bark = R(99, 88, 84);
        private static readonly Color Ice = R(134, 168, 180);
        

        [MenuItem("Dotorious/Storyboard/Open Native SB-002 to SB-006")]
        public static void Open()
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) == null)
            {
                const string message = "Build the native storyboard first from Dotorious > Storyboard.";
                if (Application.isBatchMode) throw new InvalidOperationException(message);
                EditorUtility.DisplayDialog("Storyboard Not Built", message, "OK");
                return;
            }
            if (Application.isBatchMode)
            {
                if (Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt).Any(x => x.isDirty))
                    throw new InvalidOperationException("The active scene setup has unsaved changes.");
            }
            else if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Debug.Log("Opened native storyboard: " + ScenePath);
        }

        [MenuItem("Dotorious/Storyboard/Build Native SB-002 to SB-006")]
        public static void Build()
        {
            bool exists = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null;
            if (exists)
            {
                if (Application.isBatchMode &&
                    !Environment.GetCommandLineArgs().Contains("-rebuildNativeStoryboard"))
                {
                    Debug.Log("Keeping existing scene and storyboard assets. Pass -rebuildNativeStoryboard to replace them.");
                    return;
                }
                if (!Application.isBatchMode && !EditorUtility.DisplayDialog("Rebuild Native Storyboard?",
                    "Rebuilding replaces the prototype scene and its ten editable EventSO assets. Other scenes are unchanged.",
                    "Replace Storyboard", "Keep Existing")) return;
            }

            var prior = SceneManager.GetActiveScene();
            var target = SceneManager.GetSceneByPath(ScenePath);
            bool wasOpen = target.IsValid() && target.isLoaded;
            if (wasOpen && target.isDirty) throw new InvalidOperationException("Save or close the storyboard before rebuilding.");
            if (!wasOpen)
            {
                bool untitled = Enumerable.Range(0, SceneManager.sceneCount).Select(SceneManager.GetSceneAt)
                    .Any(s => s.isLoaded && string.IsNullOrEmpty(s.path));
                if (untitled && !(Application.isBatchMode && SceneManager.sceneCount == 1 && !prior.isDirty))
                {
                    const string message = "Save or close the untitled scene before building the storyboard.";
                    if (Application.isBatchMode) throw new InvalidOperationException(message);
                    EditorUtility.DisplayDialog("Untitled Scene Is Open", message, "OK");
                    return;
                }
                target = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
                    untitled ? NewSceneMode.Single : NewSceneMode.Additive);
            }

            SceneManager.SetActiveScene(target);
            try
            {
                if (wasOpen) foreach (GameObject old in target.GetRootGameObjects()) UnityEngine.Object.DestroyImmediate(old);
                Folder("Assets/StoryIntro/Scenes"); Folder(StoryIntroEvents.EventPath); Folder("Assets/StoryIntro/Art");
                pixel = Pixel();
                font = AssetDatabase.FindAssets("t:Font", new[] { "Assets/Resources/Fonts" })
                    .Select(guid => AssetDatabase.LoadAssetAtPath<Font>(AssetDatabase.GUIDToAssetPath(guid)))
                    .FirstOrDefault(face => face != null) ?? Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

                var world = Node("IntroWorld");
                var actor = Node(StoryIntroEvents.Actor, world, 2.5f, 0);
                actor.tag = "Player";
                var body = actor.gameObject.AddComponent<Rigidbody2D>();
                body.bodyType = RigidbodyType2D.Kinematic;
                body.useFullKinematicContacts = true;
                body.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
                var actorCollider = BoxCollider(actor, new Vector2(.62f, 1.12f), new Vector2(0, .61f));
                Transform visual = HeroVisual(actor);
                visual.gameObject.SetActive(false);
                BuildTerrain(world);

                var camera = Node(StoryIntroEvents.Camera);
                camera.position = new Vector3(2.5f, 13f, -10f);
                camera.tag = "MainCamera";
                var cameraComponent = camera.gameObject.AddComponent<Camera>();
                cameraComponent.orthographic = true;
                cameraComponent.orthographicSize = 5.4f;
                cameraComponent.clearFlags = CameraClearFlags.SolidColor;
                cameraComponent.backgroundColor = R(46, 73, 91);
                camera.gameObject.AddComponent<AudioListener>();

                PaintBackground(cameraComponent);
                BuildUi();
                var regions = Node("IntroEventRegions");
                StoryIntroEvents.Build(regions, actorCollider);
                InstallOpeningBoard(world, regions);
                if (!EditorSceneManager.SaveScene(target, ScenePath))
                    throw new InvalidOperationException("Could not save " + ScenePath);
                Debug.Log("Saved native storyboard scene and ten conditional EventSOs: " + ScenePath);
            }
            finally
            {
                if (prior.IsValid() && prior.isLoaded && prior != target) SceneManager.SetActiveScene(prior);
                if (!wasOpen && target.IsValid() && target.isLoaded && SceneManager.sceneCount > 1)
                    EditorSceneManager.CloseScene(target, true);
            }
        }

        private const string UpperBoardPath = "Assets/GeneratedMaps/Stage1_Seq1_Middle-Middle/FirstJourney.prefab";
        private const float BoardOffsetX = 5.833333f, BoardSurfaceY = 17.875f;

        // Applies the authored terrain to the existing scene without recreating cutscenes
        // or overwriting their graph layouts and dialogue settings.
        public static void InstallOpeningBoard()
        {
            var prior = SceneManager.GetActiveScene();
            var scene = SceneManager.GetSceneByPath(ScenePath);
            bool wasOpen = scene.IsValid() && scene.isLoaded;
            if (!wasOpen) scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
            try
            {
                SceneManager.SetActiveScene(scene);
                var roots = scene.GetRootGameObjects();
                InstallOpeningBoard(roots.Single(r => r.name == "IntroWorld").transform,
                    roots.Single(r => r.name == "IntroEventRegions").transform);
                StoryIntroEvents.PatchBoardCues();
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save the opening route.");
                AssetDatabase.SaveAssets();
            }
            finally
            {
                if (prior.IsValid() && prior.isLoaded) SceneManager.SetActiveScene(prior);
                if (!wasOpen && SceneManager.sceneCount > 1) EditorSceneManager.CloseScene(scene, true);
            }
        }

        private static void InstallOpeningBoard(Transform world, Transform regions)
        {
            if (!world.Find("IntroWellVista"))
            {
                // Keep the board's upper wall solid while revealing the original winter landscape beyond the well.
                var vista = Node("IntroWellVista", world, 96.5f - BoardOffsetX, 25.91f - BoardSurfaceY);
                vista.localScale = new Vector3(20f, 13.8f, 1f);
                vista.gameObject.AddComponent<SpriteMask>().sprite = AssetDatabase.LoadAssetAtPath<Sprite>(PixelPath);
            }
            if (world.Find("IntroPlayableRoute")) return;
            var board = AssetDatabase.LoadAssetAtPath<GameObject>(UpperBoardPath);
            if (!board) throw new InvalidOperationException("Missing first journey board: " + UpperBoardPath);
            var route = ((GameObject)PrefabUtility.InstantiatePrefab(board, world)).transform;
            route.name = "IntroPlayableRoute";
            route.localPosition = new Vector3(170.666667f - BoardOffsetX, 15.4375f - BoardSurfaceY);
            foreach (var existing in world.Cast<Transform>().Where(t => t.name == "눈 쌓인 둑").ToArray())
                UnityEngine.Object.DestroyImmediate(existing.gameObject);

            // Original team-painted shelves form the near landscape behind the traced playable snow.
            void Shelf(string name, float x, float y, float scale)
            {
                string path = "Assets/GeneratedMaps/" + name + "/" + name + ".prefab";
                var source = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (!source) throw new InvalidOperationException(path);
                var layer = ((GameObject)PrefabUtility.InstantiatePrefab(source, world)).transform;
                layer.localPosition = new Vector3(x, y);
                layer.localScale = new Vector3(scale, .8f, 1);
                foreach (var sr in layer.GetComponentsInChildren<SpriteRenderer>(true))
                {
                    sr.sortingOrder = -10;
                    sr.color = new Color(.76f, .85f, .95f);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(sr);
                }
                foreach (var body in layer.GetComponentsInChildren<Rigidbody2D>(true))
                {
                    body.simulated = false;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(body);
                }
                foreach (var collider in layer.GetComponentsInChildren<Collider2D>(true))
                {
                    collider.enabled = false;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(collider);
                }
                PrefabUtility.RecordPrefabInstancePropertyModifications(layer);
            }
            Shelf("Intro_MapA_Middle-Middle", 20, 1.15f, 2.35f);
            Shelf("Intro_MapB_Middle-Middle", 62, 2.9f, 2.3f);
            PrefabUtility.RecordPrefabInstancePropertyModifications(route);
            Physics2D.SyncTransforms();

            float Floor(float x)
            {
                var query = new ContactFilter2D { useTriggers = false };
                var hits = new RaycastHit2D[24];
                int count = world.gameObject.scene.GetPhysicsScene2D().Raycast(new Vector2(x, 5.5f),
                    Vector2.down, 7, query, hits);
                for (int i=0;i<count;i++) if (hits[i].normal.y>.45f && hits[i].transform.IsChildOf(route)) return hits[i].point.y;
                return 0;
            }
            void Lift(Transform item)
            {
                var p = item.position;
                item.position = new Vector3(p.x,p.y + Floor(p.x),p.z);
            }
            foreach (Transform item in world)
            {
                if (item == route || item.name == "IntroWellVista" || item.name.StartsWith("Intro_Map",StringComparison.Ordinal) || item.name == StoryIntroEvents.Actor) continue;
                if (item.name == "Stone Well") item.position = new Vector3(80.38f-BoardOffsetX,0,0);
                if (item.name == StoryIntroEvents.Keeper) item.position = new Vector3(79.46f-BoardOffsetX,0,0);
                if (item.name == "IntroMachine") item.position = new Vector3(25f-BoardOffsetX,0,0);
                if (item.name == "IntroOutboundTrail" || item.name == "IntroChangedTrail")
                    foreach (Transform prop in item) Lift(prop);
                else Lift(item);
            }
            foreach (Transform trigger in regions)
            {
                if (trigger.name == "SB005_KeeperTalk_Start") trigger.position = new Vector3(79.46f-BoardOffsetX,.7f);
                Lift(trigger);
                if (trigger.name == "SB004_Outskirts_Start" || trigger.name == "SB004_WellApproach_Start" || trigger.name == "SB004_Discovery_Start")
                {
                    var pos = trigger.position;
                    trigger.position = new Vector3(pos.x,1.8f,pos.z);
                    var area = trigger.GetComponent<BoxCollider2D>();
                    area.size = new Vector2(area.size.x,5.6f);
                }
            }
            if (!world.Find("점프 안내"))
            {
                Transform sign = Node("점프 안내",world,29.2f,Floor(29.2f)+2.25f);
                var text = sign.gameObject.AddComponent<TextMesh>();
                text.text = "C  점프"; text.fontSize = 54; text.characterSize=.075f; text.anchor = TextAnchor.MiddleCenter;
                text.alignment = TextAlignment.Center; text.color=Color.white;
                var korean=AssetDatabase.FindAssets("t:Font").Select(g => AssetDatabase.LoadAssetAtPath<Font>(AssetDatabase.GUIDToAssetPath(g))).FirstOrDefault(f=> f && f.HasCharacter('점'));
                if (korean) { text.font=korean; sign.GetComponent<MeshRenderer>().sharedMaterial=korean.material; }
                sign.GetComponent<MeshRenderer>().sortingOrder = 6;
            }
        }

        private static void BuildTerrain(Transform world)
        {
            foreach (float x in new[] { -2.4f, 78.2f })
                BoxCollider(Node("Route Boundary", world, x, 1), new Vector2(.3f, 3), Vector2.zero);
            var residentGate = Node("IntroResidentGate", world, 27.6f, .75f);
            BoxCollider(residentGate, new Vector2(.45f, 1.5f), Vector2.zero);
            Box(residentGate, "Barrier rail", 0, -.15f, .8f, .16f, Bark, 4, 14);
            Box(residentGate, "Barrier post", 0, -.22f, .2f, 1.08f, Bark, 4, -8);

            for (int i = 0; i < 17; i++)
            {
                float x = i * 5.6f - 4;
                if (x > 30 && x < 47)
                {
                    Box(world, "Fallen branch", x, .25f, 1.75f, .19f, Bark, 2, -13);
                    Box(world, "Machine fragment", x + .6f, .17f, .44f, .26f, R(99, 111, 123), 3, 18);
                }
            }
            var house = Node("IntroNormalHouse", world);
            House(house, R(150, 111, 84), false);
            House(Hidden("IntroDamagedHouse", world), R(111, 87, 72), true);
            Tracks(Hidden("IntroHomeMachineTracks", world), .45f, 4, R(101, 85, 78));
            var outbound = Node("IntroOutboundTrail", world);
            Fence(outbound, 8, false); Fence(outbound, 15.2f, true);
            Tracks(outbound, 13f, 5, Ice);
            Tracks(Hidden("IntroFirstTrackContrast", world), 13f, 5, R(88, 122, 137));
            var changed = Hidden("IntroChangedTrail", world);
            Fence(changed, 8, true); Fence(changed, 15.2f, true);
            Tracks(changed, 5f, 9, R(92, 99, 111));
            Tracks(changed, 17f, 8, R(92, 99, 111));
            Tracks(changed, 38f, 7, R(92, 99, 111));
            Tracks(world, 33.8f, 7, Ice);
            Box(world, "Fallen Guide Sign", 40, .3f, .22f, 1.46f, Bark, 3, -67);
            Box(world, "Sign Board", 40.6f, .57f, .74f, .32f, R(174, 131, 85), 4, 15);
            for (int i = 0; i < 3; i++)
            {
                float x = 46f + i * 6.5f;
                Transform distant = Node("Deserted House", world, x, .04f);
                distant.localScale = Vector3.one * (i == 0 ? .67f : i == 1 ? .8f : .72f);
                House(distant, R(98, 127, 129), i == 2);
                Box(world, "Abandoned Bucket", x + 1.58f, .22f, .42f, .43f, Bark, 3, -22);
                Box(world, "Abandoned Basket", x - 1.63f, .15f, .61f, .3f, R(139, 110, 71), 3, 10);
            }
            for (int n = 0; n < 4; n++) Box(world, "Broken Well Tool", 64 + 1.42f * n, .16f, .99f, .12f, Bark, 3, 13);
            var well = Node("Stone Well", world, 72.55f);
            PaintedProp(well, "Well", 3.1f, 4);
            var resident = Hidden(StoryIntroEvents.Resident, world, 29f);
            resident.localScale = new Vector3(-1, 1, 1);
            PaintedProp(resident, "Villager", 1.75f, 7);
            var keeper = Hidden(StoryIntroEvents.Keeper, world, 75f);
            PaintedProp(keeper, "Keeper", 1.4f, 7);
            var machine = Hidden("IntroMachine", world, -1.4f);
            PaintedProp(machine, "Scout", 2.05f, 7);
        }

        private static void BuildUi()
        {
            var root = new GameObject("IntroCanvas", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster));
            root.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var scale = root.GetComponent<CanvasScaler>();
            scale.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scale.referenceResolution = new Vector2(960, 540);
            var title = Ui("IntroTitle", root.transform, Vector2.zero, new Vector2(960, 540));
            var button = BuildTitleMenu(title);
            var eventSystem = new GameObject("IntroUIEventSystem", typeof(EventSystem), typeof(StandaloneInputModule))
                .GetComponent<EventSystem>();
            eventSystem.firstSelectedGameObject = button.gameObject;
            Toast("IntroMovePrompt", root.transform, "← →  이동     C  점프", 25, -192);
            Toast("IntroResidentPrompt", root.transform, "Z  말 걸기     Z / X  다음 대사", 25, -192);
            Toast("IntroKeeperPrompt", root.transform, "Z  말 걸기     Z / X  다음 대사", 25, -192);
            Toast("IntroDashPrompt", root.transform, "Shift  짧게 구르기 · 길게 대시", 25, -192);
            Toast("IntroReturnObjective", root.transform, "집으로 돌아가기", 25, 200);
            Toast(StoryIntroEvents.Forest, root.transform, "파손된 숲길", 19, 165);
            Toast("IntroOutskirtsCue", root.transform, "마을 외곽", 19, 165);
            Toast(StoryIntroEvents.Well, root.transform, "우물로 가는 길", 19, 165);
            var left = TextBox("IntroLeftImpact", root.transform, "◀", 70, new Vector2(-380, 26), new Vector2(120, 95));
            left.gameObject.SetActive(false);
        }

        private static void Toast(string name, Transform parent, string words, int size, float y)
        {
            var rect = Ui(name, parent, new Vector2(0, y), new Vector2(306, 46));
            var image = rect.gameObject.AddComponent<Image>();
            image.color = new Color(.055f, .107f, .152f, .9f);
            image.raycastTarget = false;
            TextBox(name + " Text", rect, words, size, Vector2.zero, rect.sizeDelta);
            rect.gameObject.SetActive(false);
        }

        private static Text TextBox(string name, Transform parent, string value, int size, Vector2 at, Vector2 dimensions)
        {
            var rect = Ui(name, parent, at, dimensions);
            var text = rect.gameObject.AddComponent<Text>();
            text.font = font;
            text.text = value;
            text.fontSize = size;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = Snow;
            text.raycastTarget = false;
            return text;
        }

        private static RectTransform Ui(string name, Transform parent, Vector2 at, Vector2 dimensions)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = at;
            rect.sizeDelta = dimensions;
            return rect;
        }

        private static void House(Transform root, Color wall, bool damaged)
        {
            PaintedProp(root, damaged ? "HouseDamaged" : "House", 3.8f, 4);
        }

        private static void Fence(Transform root, float x, bool broken)
        {
            for (int i = 0; i < 4; i++)
                Box(root, "Fence post", x + i * .56f, broken && i > 0 ? .13f : .39f, .15f, .75f, Bark, 3, broken && i > 0 ? 60 : 0);
            Box(root, "Fence rail", x + .85f, broken ? .31f : .53f, 1.94f, .14f, Bark, 3, broken ? -13 : 0);
        }

        private static void Tracks(Transform root, float x, int count, Color color)
        {
            for (int i = 0; i < count; i++)
                Box(root, "Footprint", x + i * .57f, .035f + i % 2 * .047f, .29f, .065f, color, 5, i % 2 == 0 ? 17 : -15);
        }

        private static Transform Hidden(string name, Transform parent, float x = 0)
        {
            var child = Node(name, parent, x);
            child.gameObject.SetActive(false);
            return child;
        }

        private static Transform Node(string name, Transform parent = null, float x = 0, float y = 0)
        {
            var node = new GameObject(name).transform;
            node.SetParent(parent, false);
            node.localPosition = new Vector3(x, y, 0);
            return node;
        }

        private static BoxCollider2D BoxCollider(Transform target, Vector2 size, Vector2 offset)
        {
            var collider = target.gameObject.AddComponent<BoxCollider2D>();
            collider.size = size; collider.offset = offset;
            return collider;
        }

        private static void Box(Transform root, string name, float x, float y, float width, float height,
            Color color, int layer, float angle = 0)
        {
            var child = Node(name, root, x, y);
            child.localRotation = Quaternion.Euler(0, 0, angle);
            child.localScale = new Vector3(width, height, 1);
            var render = child.gameObject.AddComponent<SpriteRenderer>();
            render.sprite = pixel;
            render.color = color;
            render.sortingOrder = layer;
        }

        private static Color R(byte r, byte g, byte b) => new Color32(r, g, b, 255);

        private static void Folder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            int slash = path.LastIndexOf('/');
            Folder(path.Substring(0, slash));
            if (string.IsNullOrEmpty(AssetDatabase.CreateFolder(path.Substring(0, slash), path.Substring(slash + 1))))
                throw new InvalidOperationException("Could not create asset folder " + path);
        }

        private static Sprite Pixel()
        {
            var saved = AssetDatabase.LoadAssetAtPath<Sprite>(PixelPath);
            if (saved != null) return saved;
            var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            texture.SetPixel(0, 0, Color.white); texture.Apply();
            File.WriteAllBytes(PixelPath, texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
            AssetDatabase.ImportAsset(PixelPath, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(PixelPath);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = 1f;
            importer.mipmapEnabled = false;
            importer.filterMode = FilterMode.Point;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Sprite>(PixelPath);
        }
    }
}
