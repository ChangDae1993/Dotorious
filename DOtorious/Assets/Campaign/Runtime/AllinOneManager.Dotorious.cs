using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Dotorious.Campaign;
using JYW.Game.EventPlay;
using JYW.Game.ObjectMaker;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using Dotorious.StoryIntro;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace JYW.Game.EventPlay
{
    public partial class AllinOneManager
    {
        #region Campaign progression
        [Serializable] private sealed class Checkpoint
        {
            public int stage, route, deaths, defeats, boardRewards;
            public bool killedBoss, gloves;
            public string resolvedRoom;
        }

        private const string SaveKey = "Dotorious.Campaign.Checkpoint.1";
        public CampaignGameEvent CampaignRules { get; private set; }
        public Transform CampaignRoot { get; private set; }
        public CampaignStage[] stages => CampaignRules.stages;
        public CampaignStage paralysisStage => CampaignRules.paralysisStage;
        public Camera worldCamera { get; private set; }
        public CampaignCameraFeel cameraFeel { get; private set; }
        public CampaignSatchel Satchel { get; private set; }
        public CampaignFighter Fighter { get; private set; }
        private CampaignTerrainContact feet;
        private CampaignPauseMenu pause;
        private readonly List<CampaignBossCombat> bosses = new List<CampaignBossCombat>();
        private readonly List<CampaignTell> tells = new List<CampaignTell>();
        private readonly List<CampaignMine> mines = new List<CampaignMine>();
        private readonly List<Coroutine> campaignRoutines=new List<Coroutine>();
        private readonly Dictionary<ObjectActor2D,Action<ObjectDamageResult>> impacts = new Dictionary<ObjectActor2D,Action<ObjectDamageResult>>();
        private readonly Dictionary<ObjectActor2D,float> nextImpact = new Dictionary<ObjectActor2D,float>();
        private bool gameInitialized,hitStopped;
        private float hitRelease;
        private Scene campaignScene;
        private Text title, condition, action, health;
        private RectTransform healthBar;
        private GameObject endingPanel;
        private Button returnButton;
        public event Action<ObjectActor2D> EnemyDefeated;
        public ObjectActor2D Player { get; private set; }
        public int StageIndex => saved.stage;
        public int Chapter => ActiveStage != null ? ActiveStage.chapter : 1;
        public bool HasGloves => saved.gloves;
        public bool CanUseBoardBurst => OnJourneyBoard && (ActiveStage.routeSection.burrowAvailable ||
            ActiveStage.routeSection.unlockBurrowAtClue && investigated);
        public bool CanUseBoardHook => OnJourneyBoard && ActiveStage.routeSection.grappleAvailable;
        private bool OnJourneyBoard => ActiveStage && ActiveStage.routeSection != null && ActiveStage.routeSection.enabled;
        public bool IsBusy { get; private set; }
        public bool BlocksCombatInput => IsBusy || Time.frameCount <= consumedInputFrame + 1;
        private int consumedInputFrame = -100;
        private bool controllerReleasePending, retreatPlaying, returnArmed;
        private static bool ConfirmPressed => Keyboard.current != null &&
            (Keyboard.current.zKey.wasPressedThisFrame || Keyboard.current.xKey.wasPressedThisFrame);
        private static bool ConfirmHeld => Keyboard.current != null &&
            (Keyboard.current.zKey.isPressed || Keyboard.current.xKey.isPressed);
        public CampaignStage ActiveStage { get; private set; }
        public int DefeatedCount => saved.defeats;
        public bool IsBossFight => bossActor && !bossActor.IsDead;
        public int LivingCount => LivingEnemies();
        public int EndingMusic { get; private set; }
        public static bool HasCheckpoint => PlayerPrefs.HasKey(SaveKey);

        private Checkpoint saved = new Checkpoint();
        private GameObject room, clueObject, surrendered;
        private GameObject terrainRoot, sectionItems, leverBarrier, vaultBarrier;
        private SpriteRenderer travelingKeeper;
        private readonly List<Vector2> keeperFootsteps = new List<Vector2>();
        private readonly List<KeyValuePair<int, GameObject>> boardRewards = new List<KeyValuePair<int, GameObject>>();
        private SpriteRenderer background;
        private readonly List<ObjectActor2D> enemies = new List<ObjectActor2D>();
        private AllinOneManager presentation => this;
        private bool investigated, encounterOver, didFinish;
        private string ailment = "";
        private float ailmentUntil, nextPoisonTick;
        private ObjectDefinitionSO runtimeDefinition;
        private ObjectActor2D bossActor;

        public static void BeginNewGame()
        {
            PlayerPrefs.DeleteKey(SaveKey);
            CampaignSatchel.ResetProgress();
            PlayerPrefs.Save();
        }
        private void StoreCheckpoint()
        {
            PlayerPrefs.SetString(SaveKey, JsonUtility.ToJson(saved));
            PlayerPrefs.Save();
        }
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void ObserveCampaignLoads()
        {
            SceneManager.sceneLoaded -= EnsureCampaignManager;
            SceneManager.sceneLoaded += EnsureCampaignManager;
        }

        private static void EnsureCampaignManager(Scene scene, LoadSceneMode mode)
        {
            if (scene.name == OwningSceneName) return;
            if (Resources.LoadAll<CampaignGameEvent>("Campaign").Any(document => document.sceneName == scene.name))
                _ = Instance;
        }
        partial void CampaignStart()
        {
            gameInitialized=true;
            for(int i=0;i<SceneManager.sceneCount;i++) CampaignSceneLoaded(SceneManager.GetSceneAt(i));
        }
        partial void CampaignSceneLoaded(Scene scene)
        {
            if(!gameInitialized || !scene.isLoaded || CampaignRoot) return;
            var rules=Resources.LoadAll<CampaignGameEvent>("Campaign").FirstOrDefault(item=>item.sceneName==scene.name);
            if(!rules)return;
            CampaignRules=rules;
            campaignScene=scene;
            var roots=scene.GetRootGameObjects();
            Transform Named(string label) => roots.First(go=>go.name==label).transform;
            CampaignRoot=Named(rules.rootName);
            worldCamera=Named(rules.cameraName).GetComponent<Camera>();
            var hud=Named(rules.hudName);
            title=hud.Find("Status/Place").GetComponent<Text>();
            health=hud.Find("Status/Health").GetComponent<Text>();
            healthBar=(RectTransform)hud.Find("Status/Health track/Fill");
            condition=hud.Find("Encounter/Condition").GetComponent<Text>();
            action=hud.Find("Action").GetComponent<Text>();
            endingPanel=hud.Find("Return").gameObject;returnButton=endingPanel.GetComponent<Button>();
            cameraFeel=new CampaignCameraFeel(this,CampaignRoot.Find(rules.cameraRigName),rules.cameraSetup);
            Satchel=new CampaignSatchel(this,rules,new CampaignSatchelView(hud.Find(rules.satchelName),rules.inventoryIcons));
            if(rules.pausePrefab)pause=new CampaignPauseMenu(this,Instantiate(rules.pausePrefab,CampaignRoot));
            saved=new Checkpoint(); didFinish=inventoryOpen=retreatPlaying=returnArmed=controllerReleasePending=false;
            EndingMusic=0; consumedInputFrame=-100; IsBusy=true;
            RunCampaignSequence(EnterCampaign());
        }

        private void RunCampaignSequence(IEnumerator sequence)
        {
            campaignRoutines.Add(StartCoroutine(sequence));
        }

        private IEnumerator EnterCampaign()
        {
            if (HasCheckpoint)
            {
                try { saved = JsonUtility.FromJson<Checkpoint>(PlayerPrefs.GetString(SaveKey)) ?? new Checkpoint(); }
                catch (ArgumentException) { saved = new Checkpoint(); }
            }
            saved.stage = Mathf.Clamp(saved.stage, 0, stages.Length - 1);
            if (endingPanel) endingPanel.SetActive(false);
            if (returnButton)
            {
                returnButton.GetComponentInChildren<Text>(true).text = "Z / X   제목으로";
                var image = returnButton.GetComponent<Image>();
                if (image) image.raycastTarget = false;
            }
            yield return Satchel.InitializeEconomy(presentation);
            if(CampaignRules.impactSetup)yield return Play(CampaignRules.impactSetup);
            if (cameraFeel != null) yield return cameraFeel.Initialize(presentation);
            CreateRoom();
            yield return Arrival();
        }

        partial void CampaignSceneUnloaded(Scene scene)
        {
            if(scene==campaignScene) EndCampaign();
        }
        partial void CampaignDestroy() { EndCampaign(); }
        private void EndCampaign()
        {
            if(campaignScene==default)return;
            foreach(var handle in campaignRoutines)if(handle!=null)StopCoroutine(handle);
            campaignRoutines.Clear();
            ClearCombat();
            Satchel?.Dispose(); pause?.Dispose(); ReleaseHitStop();
            if(runtimeDefinition)Destroy(runtimeDefinition);
            Satchel=null;pause=null;cameraFeel=null;Fighter=null;feet=null;
            room=null; Player=null;ActiveStage=null; CampaignRoot=null; CampaignRules=null; worldCamera=null;
            campaignScene=default;IsBusy=false;EndingMusic=0;
        }
        private void ClearCombat()
        {
            EndBoardTravel(false);
            boardLinks.Clear();
            foreach(var pair in impacts) if(pair.Key)pair.Key.Damaged-=pair.Value;
            impacts.Clear();nextImpact.Clear();
            foreach(var enemy in enemies)if(enemy)enemy.Died-=OnEnemyDied;
            if(Player){Player.Died-=OnPlayerDied;Player.Damaged-=OnPlayerHit;}
            Fighter?.Dispose(); foreach(var boss in bosses)boss.Dispose();
            bosses.Clear();tells.Clear();mines.Clear();enemies.Clear();
        }
        private void CreateRoom()
        {
            IsBusy = true;
            ClearCombat();
            if (room) { room.SetActive(false); Destroy(room); }
            surrendered = null;
            if (runtimeDefinition) Destroy(runtimeDefinition);
            ActiveStage = stages[saved.stage];
            if (ActiveStage.role == StageRole.MushroomArena && saved.route == 2) ActiveStage = paralysisStage;
            room = new GameObject(ActiveStage.number + " " + ActiveStage.place);
            room.transform.SetParent(CampaignRoot, false);
            investigated = false; encounterOver = saved.resolvedRoom == ActiveStage.number;
            bossActor = null; ailment = ""; ailmentUntil = 0; retreatPlaying = false; controllerReleasePending = false;
            sectionItems = null;
            terrainRoot = Instantiate(ActiveStage.terrain, room.transform);
            terrainRoot.transform.position = new Vector3(ActiveStage.width / 2, ActiveStage.terrainHeight / 2, 0);
            PlaceMobilityMarkers();
            background = WorldSprite("풍경", ActiveStage.backdrop, Vector2.zero, OnJourneyBoard ? -30 : -40);
            CreateSectionItems();
            foreach (var prop in ActiveStage.decor)
            {
                var item = WorldSprite(prop.sprite.name, prop.sprite, prop.position, -1);
                item.transform.localScale = Vector3.one * prop.scale;
                item.color = new Color(.82f, .85f, .79f);
            }
            if (!OnJourneyBoard && !ActiveStage.IsSummit && !ActiveStage.bridgeCollapse) WorldSprite("다음 지역", ActiveStage.gateSprite, ActiveStage.exit, 3);
            clueObject = null;
            CreateClue();
            Player = Spawn(CampaignRules.player, ActiveStage.start, room.transform);
            Player.gameObject.name = "Player";
            // Per-run effects and temporary reversed controls must never mutate the authored player asset.
            runtimeDefinition = Instantiate(Player.Definition);
            Player.Configure(runtimeDefinition, Player.Body, Player.BodyCollider, Player.SpriteRenderer.transform, Player.SpriteRenderer, Player.Animator);
            Player.RefreshFromDefinition(true);
            if (ActiveStage.faceLeftOnEntry) Player.SetFacing(-1);
            Fighter=new CampaignFighter(this,Player); Fighter.PrepareBindings();
            feet=new CampaignTerrainContact(Player); BindImpact(Player);
            if (saved.gloves) ApplyGloves();
            Player.Died += OnPlayerDied;
            Player.Damaged += OnPlayerHit;
            PopulateEncounters();
            ConfigureBoard();
            Physics2D.SyncTransforms();
            title.text = ActiveStage.number + "    " + ActiveStage.place;
            action.text = "";
            StoreCheckpoint();
            UpdateCamera(true);
        }
        private void PopulateEncounters()
        {
            foreach (var spawn in ActiveStage.encounters)
            {
                if (encounterOver && ActiveStage.boss) continue;
                var enemy = SpawnReinforcement(spawn.enemy, spawn.position);
                if(spawn.special!=null && spawn.special.enabled)bosses.Add(new CampaignBossCombat(this,enemy,spawn.special));
                if (ActiveStage.boss) bossActor = enemy;
            }
        }
        private void CreateSectionItems()
        {
            if (!OnJourneyBoard) return;
            sectionItems = new GameObject("구역 배치");
            sectionItems.transform.SetParent(room.transform, false);
        }
        private void CreateClue()
        {
            clueObject = null;
            if (!ActiveStage.clueSprite) return;
            var renderer = WorldSprite(ActiveStage.clueName, ActiveStage.clueSprite, ActiveStage.clue, 4);
            clueObject = renderer.gameObject;
            float scale = ActiveStage.clueHeight / renderer.sprite.bounds.size.y;
            renderer.transform.localScale = Vector3.one * scale;
            float clearance = ActiveStage.clue.y - renderer.sprite.bounds.min.y * scale;
            if (!ActiveStage.IsSummit && !OnJourneyBoard) clearance -= .63f;
            renderer.transform.position = new Vector2(ActiveStage.clue.x, clearance);
        }
        private void EnterAdjacentSection()
        {
            // The adjacent EventSO owns the next encounters. Keep the map, camera, actor, equipment and velocity.
            foreach (var enemy in enemies)
            {
                if (!enemy) continue;
                enemy.Died -= OnEnemyDied;
                if (impacts.TryGetValue(enemy, out var callback)) enemy.Damaged -= callback;
                impacts.Remove(enemy);
                nextImpact.Remove(enemy);
            }
            foreach (var boss in bosses) boss.Dispose();
            bosses.Clear(); enemies.Clear(); tells.Clear(); mines.Clear();
            if (sectionItems) { sectionItems.SetActive(false); Destroy(sectionItems); }
            ActiveStage = stages[saved.stage];
            if (background) background.sprite = ActiveStage.backdrop;
            room.name = ActiveStage.number + " " + ActiveStage.place;
            bossActor = null; surrendered = null; investigated = false; encounterOver = false;
            CreateSectionItems();
            CreateClue();
            PopulateEncounters();
            ConfigureBoard();
            Physics2D.SyncTransforms();
            title.text = ActiveStage.number + "    " + ActiveStage.place;
            action.text = "";
            StoreCheckpoint();
        }
        private void ConfigureBoard()
        {
            boardRewards.Clear(); keeperFootsteps.Clear();
            travelingKeeper = null; leverBarrier = null; vaultBarrier = null;
            if (!OnJourneyBoard) return;
            var config = ActiveStage.routeSection;
            if (ActiveStage.role == StageRole.Retreat) return;
            SetBridgeActive(CampaignRules.tutorialBridgeName, false);
            SetBridgeActive(CampaignRules.midbossBridgeName, !(config.midbossBridgeCollapsed || config.collapseBridgeOnVictory && encounterOver));
            if (config.leverDoorClosed)
                leverBarrier = CreateBoardDoor("지하 통로 문", CampaignRules.leverDoorCenter, CampaignRules.leverDoorSize);
            if (!(config.openVaultOnVictory && encounterOver))
                vaultBarrier = CreateBoardDoor("씨앗 보관소 문", CampaignRules.vaultDoorCenter, CampaignRules.vaultDoorSize);
            if (CampaignRules.rewardSprite && CampaignRules.rewardPositions != null)
            {
                for (int i = 0; i < Mathf.Min(31, CampaignRules.rewardPositions.Length); i++)
                {
                    if ((saved.boardRewards & (1 << i)) != 0) continue;
                    var reward = WorldSprite("도토리 주머니", CampaignRules.rewardSprite, CampaignRules.rewardPositions[i], 4);
                    reward.transform.localScale = Vector3.one * (.82f / reward.sprite.bounds.size.y);
                    boardRewards.Add(new KeyValuePair<int, GameObject>(i, reward.gameObject));
                }
            }
            if (config.seedKeeperFollows) JoinSeedKeeper();
        }
        private void JoinSeedKeeper()
        {
            if (travelingKeeper || !CampaignRules.travelingKeeper) return;
            travelingKeeper = WorldSprite("동행하는 씨앗지기", CampaignRules.travelingKeeper, Player.transform.position, 5);
            travelingKeeper.transform.localScale = Vector3.one * (1.25f / travelingKeeper.sprite.bounds.size.y);
            TickTravelingKeeper();
        }
        private GameObject CreateBoardDoor(string label, Vector2 center, Vector2 size)
        {
            if (!CampaignRules.leverDoorSprite || size.x <= 0 || size.y <= 0) return null;
            var door = WorldSprite(label, CampaignRules.leverDoorSprite, center, 4);
            var bounds = door.sprite.bounds;
            door.transform.localScale = new Vector3(size.x / bounds.size.x, size.y / bounds.size.y, 1);
            var collider = door.gameObject.AddComponent<BoxCollider2D>();
            collider.size = bounds.size;
            collider.offset = bounds.center;
            return door.gameObject;
        }
        private void SetBridgeActive(string childName, bool value)
        {
            if (!terrainRoot || string.IsNullOrEmpty(childName)) return;
            var part = terrainRoot.transform.Find(childName);
            if (part) part.gameObject.SetActive(value);
        }
        private bool TryBoardReward(Vector2 pos)
        {
            for (int i = 0; i < boardRewards.Count; i++)
            {
                var item = boardRewards[i];
                if (Vector2.Distance(pos, item.Value.transform.position) > 1.45f) continue;
                action.text = "Z / X   도토리 주머니 열기";
                if (!ConfirmPressed) return false;
                consumedInputFrame = Time.frameCount;
                saved.boardRewards |= 1 << item.Key;
                item.Value.SetActive(false);
                boardRewards.RemoveAt(i);
                Satchel?.CollectBoardReward(CampaignRules.rewardGold);
                StoreCheckpoint();
                return true;
            }
            return false;
        }
        private void TickTravelingKeeper()
        {
            if (!travelingKeeper || !Player) return;
            var foot = new Vector2(Player.transform.position.x, Player.BodyCollider.bounds.min.y);
            if (keeperFootsteps.Count == 0 || Vector2.Distance(foot, keeperFootsteps[keeperFootsteps.Count - 1]) >= .10f)
                keeperFootsteps.Add(foot);
            float distance = 0;
            int first = keeperFootsteps.Count - 1;
            while (first > 0 && distance < 1.35f)
            {
                distance += Vector2.Distance(keeperFootsteps[first], keeperFootsteps[first - 1]);
                first--;
            }
            if (first > 0) keeperFootsteps.RemoveRange(0, first);
            var target = keeperFootsteps[0];
            target.y -= travelingKeeper.sprite.bounds.min.y * travelingKeeper.transform.localScale.y;
            travelingKeeper.transform.position = target;
            travelingKeeper.flipX = !Player.IsFacingRight;
        }

        private SpriteRenderer WorldSprite(string label, Sprite sprite, Vector2 point, int order)
        {
            var go = new GameObject(label);
            go.transform.SetParent(sectionItems ? sectionItems.transform : room.transform, false);
            go.transform.position = point;
            var sr = go.AddComponent<SpriteRenderer>(); sr.sprite = sprite; sr.sortingOrder = order;
            return sr;
        }

        private IEnumerator Arrival()
        {
            if (ActiveStage.role == StageRole.Retreat)
            {
                IsBusy = false;
                if (!encounterOver && ActiveStage.arrival) presentation.PlayEvent(ActiveStage.arrival, CampaignRoot.gameObject);
                yield break;
            }
            if (!encounterOver) yield return Play(ActiveStage.arrival);
            IsBusy = false;
        }
        private IEnumerator Play(EventSO cue)
        {
            if (!cue) yield break;
            var previouslyBusy = IsBusy;
            IsBusy = true;
            StopActors(true);
            presentation.PlayEvent(cue, CampaignRoot.gameObject);
            yield return null;
            while (presentation && presentation.IsEventRunning) yield return null;
            StopActors(false);
            IsBusy = previouslyBusy;
        }
        private void StopActors(bool pause)
        {
            if (Player && !Player.IsDead)
            {
                var controls = Player.GetComponent<ObjectPlayerController2D>();
                controls.enabled = false;
                controllerReleasePending = !pause;
                if (!pause) consumedInputFrame = Time.frameCount;
                if (pause) Player.Body.linearVelocity = Vector2.zero;
                Player.Body.simulated = !pause;
            }
            foreach (var actor in enemies)
            {
                if (!actor || actor.IsDead) continue;
                actor.GetComponent<ObjectMonsterBrain2D>().enabled = !pause;
                if (pause) actor.Body.linearVelocity = Vector2.zero;
                actor.Body.simulated = !pause;
            }
        }
        public bool CanShop => !IsBusy && !didFinish && ActiveStage && !ActiveStage.boss && LivingEnemies() == 0;
        public void SetInventoryOpen(bool open)
        {
            if (open && (IsBusy || didFinish)) return;
            if (open == inventoryOpen) return;
            inventoryOpen = open;
            IsBusy = open;
            StopActors(open);
        }
        private bool inventoryOpen;

        private int LivingEnemies()
        {
            int total = 0;
            foreach (var enemy in enemies) if (enemy && !enemy.IsDead) total++;
            return total;
        }
        private void CampaignGameplayInput()
        {
            if (!Player || !ActiveStage) return;
            if (didFinish)
            {
                if (!returnArmed) returnArmed = !ConfirmHeld;
                else if (ConfirmPressed) ReturnToTitle();
                return;
            }
            if (controllerReleasePending && !BlocksCombatInput && !Player.IsDead)
            {
                controllerReleasePending = false;
                Player.GetComponent<ObjectPlayerController2D>().enabled = ailment != "마비";
            }
            var active = LivingEnemies();
            health.text = "HP   " + Player.CurrentHealth + " / " + Player.MaxHealth;
            healthBar.localScale = new Vector3(Player.CurrentHealthRatio, 1, 1);
            condition.text = ActiveStage.boss && active > 0 ? BossStatus() :
                active > 0 ? "남은 적   " + active : !investigated && clueObject && !ActiveStage.optionalClue ? ActiveStage.clueName : "길이 열렸다";
            if (OnJourneyBoard && (!ActiveStage.boss || encounterOver))
            {
                var section = ActiveStage.routeSection;
                string objective = investigated && !string.IsNullOrEmpty(section.afterClueObjective)
                    ? section.afterClueObjective : section.objective;
                if (!string.IsNullOrEmpty(objective)) condition.text = objective;
            }
            if (Time.time < ailmentUntil) condition.text += "    ·    " + ailment;
            if (IsBusy || Player.IsDead) return;
            if (boardTravel != null) return;
            if (Player.transform.position.y < -3f)
            {
                Player.ForceDeath();
                return;
            }
            Vector2 pos = Player.transform.position;
            if (pos.x < .4f || pos.x > ActiveStage.width - .4f)
                Player.Body.position = new Vector2(Mathf.Clamp(pos.x, .4f, ActiveStage.width - .4f), pos.y);
            var route = ActiveStage.routeSection;
            bool nearClue = clueObject && !investigated && Vector2.Distance(pos, ActiveStage.clue) < (OnJourneyBoard ? route.clueRadius : 2.6f);
            bool nearExit = Vector2.Distance(pos, ActiveStage.exit) < (OnJourneyBoard ? route.exitRadius : 2.5f);
            bool pressToInvestigate = ActiveStage.optionalClue || OnJourneyBoard && route.interactToInvestigate;
            bool clueReady = !OnJourneyBoard || !route.clearEnemiesBeforeClue || active == 0;
            action.text = nearClue && pressToInvestigate && clueReady ? "Z / X   " + ActiveStage.clueName : "";
            if (OnJourneyBoard && string.IsNullOrEmpty(action.text) && route.hintRadius > 0 &&
                Vector2.Distance(pos, route.hintPosition) <= route.hintRadius)
                action.text = route.passageHint;
            if (OnJourneyBoard && TryBoardReward(pos)) return;
            if (OnJourneyBoard && TryBoardMobilityInput(pos)) return;
            if (nearClue && clueReady && (!pressToInvestigate || ConfirmPressed))
            {
                consumedInputFrame = Time.frameCount;
                RunCampaignSequence(Investigate());
                return;
            }
            if (!encounterOver && active == 0 && ActiveStage.boss && (!ActiveStage.IsSummit || investigated))
            { RunCampaignSequence(ResolveBoss()); return; }
            if (ActiveStage.role == StageRole.Retreat && ActiveStage.bridgeCollapse && encounterOver && !retreatPlaying)
            {
                action.text = "기계를 따라 다리로";
                if (nearExit && Player.GetComponent<ObjectPlayerController2D>().IsGrounded)
                {
                    RunCampaignSequence(DropFromOpeningBridge());
                    return;
                }
            }
            if (nearExit)
            {
                if (active > 0 && !(OnJourneyBoard && route.allowExitWithEnemies)) action.text = "남은 적을 물리치면 길이 열립니다";
                else if (!investigated && clueObject && !ActiveStage.optionalClue) action.text = ActiveStage.clueName + " 조사";
                else if (retreatPlaying) action.text = "벌목기가 숲으로 달아나고 있다";
                else if ((!ActiveStage.boss || encounterOver) && !(ActiveStage.role == StageRole.Retreat && ActiveStage.bridgeCollapse))
                { RunCampaignSequence(Advance()); return; }
            }
            foreach (var foe in enemies)
                if (foe && !foe.IsDead && foe.transform.position.y < -3) foe.ForceDeath();
            TickAilment();
        }

        private string BossStatus()
        {
            foreach (var enemy in enemies)
                if (enemy && !enemy.IsDead) return enemy.Data.displayName + "    " + enemy.CurrentHealth + " / " + enemy.MaxHealth;
            return "";
        }
        private IEnumerator Investigate()
        {
            IsBusy = true; investigated = true;
            if (!ActiveStage.IsSummit) EmitGameSignal("Clue.Found",Player.gameObject);
            if (ActiveStage.awardsGloves && !saved.gloves) { saved.gloves = true; ApplyGloves(); StoreCheckpoint(); }
            if (clueObject && !ActiveStage.keepClueVisible) clueObject.SetActive(false);
            yield return Play(ActiveStage.investigation);
            if (OnJourneyBoard && ActiveStage.routeSection.keeperJoinsAfterClue) JoinSeedKeeper();
            if (OnJourneyBoard && ActiveStage.routeSection.openLeverAfterClue && leverBarrier)
                leverBarrier.SetActive(false);
            IsBusy = false;
        }
        private void ApplyGloves()
        {
            foreach (var attack in runtimeDefinition.Data.player.attacks)
            { attack.cooldownSeconds *= CampaignRules.gloveCooldownMultiplier; attack.recoverySeconds *= CampaignRules.gloveCooldownMultiplier; }
        }

        public bool IsBossActor(ObjectActor2D actor) => actor && actor == bossActor;
        public ObjectActor2D SpawnReinforcement(EnemySO definition, Vector2 point)
        {
            var enemy = Spawn(definition,point,sectionItems ? sectionItems.transform : room.transform);
            BindImpact(enemy);
            if(CampaignRules.tellPrefab)
            {
                var tell=Instantiate(CampaignRules.tellPrefab,enemy.transform);
                tells.Add(new CampaignTell(this,enemy,tell.GetComponent<LineRenderer>()));
            }
            enemy.Died += OnEnemyDied;
            enemy.SetFacing(-1);
            enemies.Add(enemy);
            return enemy;
        }
        private void OnEnemyDied(ObjectActor2D actor)
        {
            if (actor == bossActor && ActiveStage.role == StageRole.Retreat)
            {
                var fleeing = WorldSprite("FleeingMachine", actor.SpriteRenderer.sprite, actor.SpriteRenderer.transform.position, 7);
                fleeing.flipX = actor.SpriteRenderer.flipX;
                fleeing.transform.localScale = actor.SpriteRenderer.transform.lossyScale;
            }
            else if (actor == bossActor)
            {
                var standIn = WorldSprite(actor.Data.displayName, actor.SpriteRenderer.sprite, actor.SpriteRenderer.transform.position, 7);
                standIn.flipX = actor.SpriteRenderer.flipX;
                standIn.color = new Color(.82f, .79f, .72f);
                standIn.transform.localScale = new Vector3(1, .78f, 1);
                surrendered = standIn.gameObject;
            }
            saved.defeats++;
            EnemyDefeated?.Invoke(actor);
        }
        private IEnumerator ResolveBoss()
        {
            encounterOver = true;
            if (ActiveStage.role == StageRole.Retreat)
            {
                var firstRoom = room;
                retreatPlaying = true;
                if (ActiveStage.victory)
                {
                    presentation.PlayEvent(ActiveStage.victory, CampaignRoot.gameObject);
                    yield return null;
                    while (firstRoom == room && presentation.IsEventRunning) yield return null;
                }
                if (firstRoom == room)
                {
                    retreatPlaying = false;
                    saved.resolvedRoom = ActiveStage.number;
                    StoreCheckpoint();
                }
                yield break;
            }
            IsBusy = true;
            yield return Play(ActiveStage.victory);
            if (OnJourneyBoard && ActiveStage.routeSection.beforeVerdict)
                yield return Play(ActiveStage.routeSection.beforeVerdict);
           
            {
                presentation.SetGlobals(ActiveStage.IsSummit ? "Campaign.SummitVerdict" : "Campaign.Verdict", 0);
                yield return Play(ActiveStage.IsSummit ? CampaignRules.summitVerdict : CampaignRules.verdict);
                var decision = presentation.GetGlobal<int>(ActiveStage.IsSummit ? "Campaign.SummitVerdict" : "Campaign.Verdict");
                if (decision == 2)
                {
                    saved.killedBoss = true;
                    if (surrendered) surrendered.SetActive(false);
                }
            }
            if (ActiveStage.IsSummit)
            {
                title.transform.parent.gameObject.SetActive(false);
                condition.transform.parent.gameObject.SetActive(false);
                action.gameObject.SetActive(false);
                EndingMusic = saved.deaths > 0 ? 3 : saved.killedBoss ? 2 : 1;
                yield return Play(EndingMusic == 3 ? CampaignRules.badEnding : EndingMusic == 2 ? CampaignRules.darkEnding : CampaignRules.trueEnding);
                didFinish = true;
                StopActors(true);
                PlayerPrefs.DeleteKey(SaveKey); PlayerPrefs.Save();
                endingPanel.SetActive(true);
            }
            else
            {
                saved.resolvedRoom = ActiveStage.number;
                if (OnJourneyBoard && ActiveStage.routeSection.openVaultOnVictory && vaultBarrier)
                    vaultBarrier.SetActive(false);
                if (OnJourneyBoard && ActiveStage.routeSection.collapseBridgeOnVictory)
                    SetBridgeActive(CampaignRules.midbossBridgeName, false);
                StoreCheckpoint();
                IsBusy = false;
            }
        }
        private IEnumerator DropFromOpeningBridge()
        {
            IsBusy = true;
            consumedInputFrame = Time.frameCount;
            var controls = Player.GetComponent<ObjectPlayerController2D>();
            controls.enabled = false;
            // The authored EventSO removes the supporting collider. Keep the body simulated
            // so the player falls under gravity while the native screen fade covers the drop.
            Player.Body.linearVelocity = Vector2.zero;
            presentation.PlayEvent(ActiveStage.bridgeCollapse, room);
            yield return null;
            while (presentation && presentation.IsEventRunning) yield return null;
            yield return Advance();
        }

        private IEnumerator Advance()
        {
            IsBusy = true;
            if (!ActiveStage.boss) yield return Play(ActiveStage.victory);
            if (ActiveStage.role == StageRole.MushroomFork)
            {
                presentation.SetGlobals("Campaign.MushroomRoute", 0);
                yield return Play(CampaignRules.fork);
                saved.route = presentation.GetGlobal<int>("Campaign.MushroomRoute");
            }
            if (saved.stage + 1 < stages.Length)
            {
                var next = stages[saved.stage + 1];
                bool adjacent = OnJourneyBoard && ActiveStage.role != StageRole.Retreat &&
                    next.routeSection != null && next.routeSection.enabled && next.terrain == ActiveStage.terrain;
                saved.stage++;
                if (adjacent) EnterAdjacentSection();
                else CreateRoom();
                yield return Arrival();
            }
        }
        private void OnPlayerDied(ObjectActor2D actor)
        {
            if (didFinish) return;
            EmitGameSignal("Player.Defeat",actor.gameObject);
            IsBusy = true; saved.deaths++; StoreCheckpoint(); RunCampaignSequence(Retry());
        }
        private IEnumerator Retry()
        {
            action.text = "쓰러졌다  ·  마지막 장소로 돌아갑니다";
            yield return new WaitForSecondsRealtime(1.1f);
            CreateRoom(); yield return Arrival();
        }

        private void OnPlayerHit(ObjectDamageResult result)
        {
            if (result.IsDead || !result.Request.Source || result.Request.Cause == ObjectDamageCause.Environment) return;
            var source = result.Request.Source.GetComponentInParent<ObjectActor2D>();
            if (!source || source.Kind != ObjectKind.Monster) return;
            foreach(var rule in CampaignRules.ailments)
            {
                if(rule.enemy!=source.Definition || rule.attackOnly && result.Request.Cause!=ObjectDamageCause.Attack)continue;
                SetAilment(rule.effect, source.CurrentHealthRatio<=.5f && rule.enragedSeconds>0 ? rule.enragedSeconds : rule.seconds);
                break;
            }
            if (ailment == "속박" && result.AppliedDamage > 0) RunCampaignSequence(CurseDamage(result));
        }
        private IEnumerator CurseDamage(ObjectDamageResult hit)
        {
            var originalPlayer = Player;
            yield return new WaitForSeconds(hit.Request.InvulnerabilitySeconds + .01f);
            if (!IsBusy && Player && originalPlayer == Player && !Player.IsDead && Time.time < ailmentUntil && ailment == "속박")
                ApplyStatusDamage(hit.AppliedDamage);
        }
        private void SetAilment(string effect, float seconds)
        {
            if (ailment != effect) ClearAilment();
            if (effect == "혼란" && ailment != effect)
            {
                var settings = runtimeDefinition.Data.player;
                (settings.moveLeftKey, settings.moveRightKey) = (settings.moveRightKey, settings.moveLeftKey);
            }
            ailment = effect; ailmentUntil = Time.time + seconds;
            if (effect == "중독" && nextPoisonTick < Time.time) nextPoisonTick = Time.time + 1;
        }
        private void TickAilment()
        {
            if (string.IsNullOrEmpty(ailment)) return;
            if (Time.time >= ailmentUntil) { ClearAilment(); return; }
            if (ailment == "마비") { Player.GetComponent<ObjectPlayerController2D>().enabled = false; Player.Body.linearVelocity = new Vector2(0,Player.Body.linearVelocity.y); }
            if (ailment == "중독" && Time.time >= nextPoisonTick)
            {
                nextPoisonTick = Time.time + 1;
                ApplyStatusDamage(1);
            }
        }
        private void ApplyStatusDamage(int amount)
        {
            // Armor was already applied to the incoming hit. A dodge's temporary full guard still blocks a tick.
            int defense = Player.Data.core.defense;
            if (defense > int.MaxValue - amount) return;
            Player.TryReceiveDamage(new ObjectDamageRequest(amount + defense, null, Player.transform.position, 0, 0, ObjectDamageCause.Environment));
        }
        private void ClearAilment()
        {
            if (ailment == "혼란")
            {
                var settings = runtimeDefinition.Data.player;
                (settings.moveLeftKey, settings.moveRightKey) = (settings.moveRightKey, settings.moveLeftKey);
            }
            if (ailment == "마비" && !BlocksCombatInput) Player.GetComponent<ObjectPlayerController2D>().enabled = true;
            ailment = ""; ailmentUntil = 0;
        }
        partial void CampaignUpdate()
        {
            if (!CampaignRoot)return;
            if(hitStopped && (Time.unscaledTime>=hitRelease || IsBusy))ReleaseHitStop();
            CampaignGameplayInput(); Satchel?.Tick(); pause?.Tick();
            for(int i=mines.Count-1;i>=0;i--)
            {
                if(!mines[i].gameObject)mines.RemoveAt(i);
                else mines[i].Tick();
            }
        }
        partial void CampaignFixedUpdate()
        {
            if(!CampaignRoot || !Player)return;
            if (boardTravel != null) { TickBoardTravel(); return; }
            Fighter?.PhysicsTick();
            foreach(var boss in bosses)boss.PhysicsTick();
            feet?.PhysicsTick();
        }
        partial void CampaignAfterActorsUpdate() { Fighter?.Tick(); }
        partial void CampaignLateUpdate()
        {
            if(!CampaignRoot || !Player)return;
            Fighter?.Tick();
            Fighter?.DrawMotion();
            TickTravelingKeeper();
            for(int i=tells.Count-1;i>=0;i--) { if(tells[i].Alive)tells[i].Draw();else tells.RemoveAt(i); }
            UpdateCamera(false);
        }
        private void ArmMine(CampaignMine mine) => mines.Add(mine);
        private void UpdateCamera(bool snap)
        {
            if (!worldCamera || !Player || !ActiveStage) return;
            if (cameraFeel != null) cameraFeel.Track(worldCamera, Player, ActiveStage, IsBusy, snap);
            else
            {
                float halfWidth = Mathf.Min(ActiveStage.width / 2, worldCamera.orthographicSize * worldCamera.aspect);
                worldCamera.transform.position = new Vector3(Mathf.Clamp(Player.transform.position.x, halfWidth, ActiveStage.width - halfWidth),
                    Mathf.Max(worldCamera.orthographicSize, Player.transform.position.y + 1.5f), -10);
            }
            if (!background || !background.sprite) return;
            float half = worldCamera.orthographicSize;
            float horizontal = half * worldCamera.aspect;
            float progress = Mathf.Clamp(worldCamera.transform.position.x / ActiveStage.width * 2 - 1, -1, 1);
            var parallax = worldCamera.transform.right * (-progress * horizontal * .04f);
            background.transform.SetPositionAndRotation(worldCamera.transform.position + new Vector3(0,0,15) + parallax, worldCamera.transform.rotation);
            var size = background.sprite.bounds.size;
            float scale = Mathf.Max(2 * horizontal / size.x, 2 * half / size.y);
            background.transform.localScale = Vector3.one * scale * 1.06f;
        }
        public void ReturnToTitle() { Time.timeScale = 1; SceneManager.LoadScene(CampaignRules.endingScene); }
        #endregion

        #region Combat and movement
        private readonly Dictionary<CampaignMobilityPoint, LineRenderer> boardLinks = new Dictionary<CampaignMobilityPoint, LineRenderer>();
        private readonly Collider2D[] boardOverlaps = new Collider2D[24];
        private readonly RaycastHit2D[] boardHits = new RaycastHit2D[24];
        private CampaignMobilityPoint boardTravel;
        private Vector2 boardOrigin, boardTarget, boardWaypoint;
        private float boardElapsed;
        private ObjectPlayerController2D boardController;
        private float boardGravity;
        private int boardSpriteOrder;
        private CapsuleCollider2D boardCapsule;
        private Vector2 boardCapsuleSize;
        private Bounds boardStandingBounds;

        private void PlaceMobilityMarkers()
        {
            if (!OnJourneyBoard || CampaignRules.mobilityPoints == null) return;
            foreach (var point in CampaignRules.mobilityPoints)
            {
                if (point == null) continue;
                var prefab = point.kind == CampaignMobilityKind.Burrow ? CampaignRules.burrowMarker : CampaignRules.grappleMarker;
                if (!prefab) continue;
                var marker = Instantiate(prefab, point.position, Quaternion.identity, room.transform);
                boardLinks[point] = marker.transform.Find("Tether")?.GetComponent<LineRenderer>();
            }
        }

        private bool TryBoardMobilityInput(Vector2 pos)
        {
            var keyboard = Keyboard.current;
            var settings = Player.Data.player;
            if (BlocksCombatInput || keyboard == null || settings.boardAbilityKey == Key.None || ailment == "마비") return false;
            var controller = Player.GetComponent<ObjectPlayerController2D>();
            if (!controller.enabled || controller.IsAttacking) return false;
            bool aimHigh = keyboard.upArrowKey.isPressed;
            CampaignMobilityPoint selected = null;
            float best = float.PositiveInfinity;
            foreach (var item in boardLinks)
            {
                var point = item.Key;
                var offset = point.position - pos;
                bool burrow = point.kind == CampaignMobilityKind.Burrow;
                if (burrow ? !CanUseBoardBurst || !controller.IsGrounded : !CanUseBoardHook || point.destination.y + 1f < pos.y) continue;
                float range = burrow ? settings.burrowRange : settings.grappleRange;
                if (offset.sqrMagnitude > range * range) continue;
                float score = offset.magnitude / Mathf.Max(.1f, range);
                if (burrow == aimHigh) score += 1.1f;
                if (!burrow && Mathf.Abs(offset.x) > 1f && (offset.x > 0) != Player.IsFacingRight) score += .18f;
                if (score >= best) continue;
                selected = point;
                best = score;
            }
            if (selected == null) return false;
            if (string.IsNullOrEmpty(action.text))
                action.text = settings.boardAbilityKey + (selected.kind == CampaignMobilityKind.Burrow ? "   땅굴 돌진" : "   덩굴 후킹");
            if (!keyboard[settings.boardAbilityKey].wasPressedThisFrame) return false;
            var shape = Player.BodyCollider.bounds;
            float sole = pos.y - shape.min.y;
            Vector2 target = selected.destination + Vector2.up * (sole + .065f);
            if (!BoardSpaceOpen(target, shape))
            {
                // The same key can be a combat binding elsewhere. A blocked tunnel still consumes its press.
                consumedInputFrame = Time.frameCount;
                controller.enabled = false;
                controllerReleasePending = true;
                action.text = "출구가 막혀 있다";
                return true;
            }
            boardTravel = selected;
            boardController = controller;
            boardOrigin = Player.Body.position;
            boardTarget = target;
            boardStandingBounds = shape;
            boardElapsed = 0;
            boardGravity = Player.Body.gravityScale;
            controller.enabled = false;
            Player.Body.gravityScale = 0;
            Player.Body.linearVelocity = Vector2.zero;
            if (selected.kind == CampaignMobilityKind.Burrow)
            {
                Player.Body.simulated = false;
                boardSpriteOrder = Player.SpriteRenderer.sortingOrder;
                // Keep the painted ground in front of the diver while their feet pass beneath it.
                Player.SpriteRenderer.sortingOrder = Mathf.Min(boardSpriteOrder, -20);
            }
            else
            {
                if (selected.tuckWidth > 0 && selected.tuckWidth < 1 && Player.BodyCollider is CapsuleCollider2D capsule)
                {
                    boardCapsule = capsule;
                    boardCapsuleSize = capsule.size;
                    capsule.size = new Vector2(boardCapsuleSize.x * Mathf.Max(.5f, selected.tuckWidth), boardCapsuleSize.y);
                }
                // Pull up on the open side of the lip before moving the capsule onto its top.
                float side = Mathf.Sign(target.x - selected.position.x);
                float clearX = selected.position.x - side * (shape.extents.x + .42f);
                boardWaypoint = selected.releaseInAir ? target : new Vector2(clearX, target.y + .14f);
                if (selected.approach != Vector2.zero)
                    boardWaypoint = selected.approach + Vector2.up * (sole + .065f);
                if (boardLinks[selected] is LineRenderer line)
                {
                    line.enabled = true; line.positionCount = 2;
                    line.SetPosition(0, pos); line.SetPosition(1, selected.position);
                }
            }
            return true;
        }

        private bool BoardSolid(Collider2D collider)
        {
            return collider && !collider.isTrigger && !collider.GetComponentInParent<ObjectActor2D>();
        }

        private bool BoardSpaceOpen(Vector2 centre, Bounds shape)
        {
            // The authored destination describes feet. Test the whole capsule before committing to a tunnel.
            var size = (Vector2)shape.size - Vector2.one * .025f;
            var filter = new ContactFilter2D { useTriggers = false };
            int count = Physics2D.OverlapCapsule(centre, size, CapsuleDirection2D.Vertical, 0, filter, boardOverlaps);
            for (int i = 0; i < count; i++) if (BoardSolid(boardOverlaps[i])) return false;
            return true;
        }

        private void TickBoardTravel()
        {
            if (IsBusy || !Player || Player.IsDead) { EndBoardTravel(false); return; }
            var settings = Player.Data.player;
            var body = Player.Body;
            boardElapsed += Time.fixedDeltaTime;
            if (boardTravel.kind == CampaignMobilityKind.Burrow)
            {
                float t = Mathf.Clamp01(boardElapsed / Mathf.Max(.1f, settings.burrowDuration));
                var next = Vector2.Lerp(boardOrigin, boardTarget, Mathf.SmoothStep(0, 1, t));
                next.y -= Mathf.Sin(t * Mathf.PI) * Mathf.Max(.1f, settings.burrowDepth);
                Player.transform.position = next;
                body.position = next;
                if (t >= 1) EndBoardTravel(BoardSpaceOpen(boardTarget, boardStandingBounds));
                return;
            }
            Vector2 from = body.position;
            if (Vector2.Distance(from, boardWaypoint) < .06f) boardWaypoint = boardTarget;
            Vector2 to = Vector2.MoveTowards(from, boardWaypoint, Mathf.Max(.1f, settings.grappleSpeed) * Time.fixedDeltaTime);
            Vector2 delta = to - from;
            if (!BoardStepClear(delta))
            {
                // A hook at a platform lip can be fired from just below it. Slide toward the open
                // side under a ceiling, or upward alongside a wall, using the same capsule sweep.
                var across = new Vector2(delta.x, 0);
                var up = new Vector2(0, delta.y);
                if (across.sqrMagnitude > .0001f && BoardStepClear(across)) to = from + across;
                else if (up.sqrMagnitude > .0001f && BoardStepClear(up)) to = from + up;
                else { EndBoardTravel(false); return; }
            }
            body.position = to;
            body.linearVelocity = Vector2.zero;
            if (boardLinks[boardTravel] is LineRenderer line) line.SetPosition(0, to);
            if (Vector2.Distance(to, boardTarget) < .025f) EndBoardTravel(true);
        }

        private bool BoardStepClear(Vector2 delta)
        {
            if (delta.sqrMagnitude < .000001f) return true;
            var direction = delta.normalized;
            var filter = new ContactFilter2D { useTriggers = false };
            int count = Player.BodyCollider.Cast(direction, filter, boardHits, delta.magnitude + .015f);
            for (int i = 0; i < count; i++)
            {
                var hit = boardHits[i];
                if (BoardSolid(hit.collider) && Vector2.Dot(hit.normal, direction) < -.05f &&
                    hit.distance < delta.magnitude + .015f) return false;
            }
            return true;
        }

        private void EndBoardTravel(bool reached)
        {
            if (boardTravel == null) return;
            var point = boardTravel;
            boardTravel = null;
            if (boardLinks.TryGetValue(point, out var line) && line) line.enabled = false;
            if (!Player || !Player.Body) return;
            var body = Player.Body;
            bool burrow = point.kind == CampaignMobilityKind.Burrow;
            if (boardCapsule)
            {
                if (!reached && !BoardSpaceOpen(body.position, boardStandingBounds))
                {
                    Player.transform.position = boardOrigin;
                    body.position = boardOrigin;
                }
                boardCapsule.size = boardCapsuleSize;
                boardCapsule = null;
            }
            if (burrow)
            {
                Player.SpriteRenderer.sortingOrder = boardSpriteOrder;
                Player.transform.position = reached ? boardTarget : boardOrigin;
            }
            body.simulated = !IsBusy && !Player.IsDead;
            if (burrow) body.position = reached ? boardTarget : boardOrigin;
            body.gravityScale = boardGravity;
            if (!body.simulated) return;
            boardController.enabled = ailment != "마비";
            if (!reached) return;
            if (burrow)
            {
                body.linearVelocity = Vector2.up * Mathf.Min(4.5f, Player.Data.player.jumpForce * .48f);
                int damage = Player.Data.player.burrowDamage;
                foreach (var enemy in enemies)
                    if (damage > 0 && enemy && enemy.isActiveAndEnabled && !enemy.IsDead && Vector2.Distance(enemy.BodyCollider.ClosestPoint(body.position), body.position) <= 1.35f)
                        enemy.TryReceiveDamage(new ObjectDamageRequest(damage, Player.gameObject, body.position, .15f, 1.5f, ObjectDamageCause.Attack));
            }
            else if (point.releaseInAir)
                body.linearVelocity = new Vector2(Player.IsFacingRight ? 2f : -2f, 1.4f);
        }

        private void BindImpact(ObjectActor2D target)
        {
            Action<ObjectDamageResult> handler = hit=>HandleImpact(target,hit);
            impacts.Add(target,handler); target.Damaged+=handler;
        }
        private void HandleImpact(ObjectActor2D target,ObjectDamageResult hit)
        {
            var request=hit.Request;
            if(IsBusy || hit.AppliedDamage<=0 || !request.Source || (request.Cause!=ObjectDamageCause.Attack && request.Cause!=ObjectDamageCause.Contact))return;
            var attacker=request.Source.GetComponentInParent<ObjectActor2D>();
            if(!attacker || attacker!=Player && target!=Player)return;
            var ctrl=attacker.GetComponent<ObjectPlayerController2D>();
            string kind;
            if(target==Player)kind="Hurt";
            else if(hit.IsDead || ctrl && ctrl.IsAttacking && ctrl.CurrentAttackIndex==0 && ctrl.CurrentComboStep==2)kind="Finisher";
            else if(ctrl && ctrl.IsAttacking && (ctrl.CurrentAttackIndex==1 || ctrl.CurrentAttackIndex==2))kind="Heavy";
            else kind="Light";
            float now=Time.unscaledTime;
            if(kind!="Finisher" && nextImpact.TryGetValue(target,out var until) && now<until)return;
            const string prefix="Campaign.Impact.";
            nextImpact[target]=now+Mathf.Max(0,GetGlobal<float>(prefix+"Interval"));
            if (!hit.IsDead) EmitGameSignal("Impact."+kind,target.gameObject);
            cameraFeel?.OnConfirmed(target,hit);
            float duration=GetGlobal<float>(prefix+kind+"Stop");
            if(duration<=0 || !hitStopped && !Mathf.Approximately(Time.timeScale,1))return;
            if(hitStopped && !Mathf.Approximately(Time.timeScale,.065f)){hitStopped=false;return;}
            Time.timeScale=.065f;hitStopped=true;
            hitRelease=Mathf.Max(hitRelease,now+Mathf.Clamp(duration,0,.12f));
        }
        private void ReleaseHitStop()
        {
            if(!hitStopped)return;
            if(Mathf.Approximately(Time.timeScale,.065f))Time.timeScale=1;
            hitStopped=false;hitRelease=0;
        }

        // All five clips target the artwork's SpriteRenderer. Physics, facing and action timing
        // stay with the actor. The ordinary Animator retains ownership of attacks and ground travel.
        private sealed class PlayerMotionPlayback
        {
            private float airborneSeconds, contactSeconds, phaseStarted;
            private bool airborne, rose;
            private AnimationClip previous;

            public void Draw(SpriteRenderer renderer, ObjectPlayerMotionSettings profile, bool grounded,
                float verticalSpeed, bool show, float rollProgress)
            {
                if (!renderer || profile == null) return;
                if (airborne && grounded && verticalSpeed < -.9f) grounded = false;
                if (!grounded)
                {
                    rose |= verticalSpeed > .1f;
                    airborneSeconds += Time.deltaTime;
                    contactSeconds = 0;
                }
                else if (airborne)
                {
                    // One lost contact at a tile seam is not a landing.
                    contactSeconds = airborneSeconds >= .075f ? profile.landingSeconds : 0;
                    airborneSeconds = 0;
                    rose = false;
                }
                airborne = !grounded;

                AnimationClip clip = null;
                float progress = -1;
                if (show)
                {
                    if (rollProgress >= 0 && profile.roll)
                    {
                        clip = profile.roll;
                        progress = rollProgress;
                    }
                    else if (!grounded && (rose || airborneSeconds >= .05f))
                    {
                        float threshold = Mathf.Max(0, profile.apexSpeed);
                        clip = verticalSpeed > threshold ? profile.ascent :
                            !rose || verticalSpeed < -threshold ? profile.fall : profile.apex;
                    }
                    else if (contactSeconds > 0)
                    {
                        clip = profile.landing;
                        progress = 1 - contactSeconds / profile.landingSeconds;
                    }
                }

                if (previous != clip) phaseStarted = Time.time;
                previous = clip;
                if (clip)
                {
                    float seconds = progress >= 0 ? Mathf.Clamp01(progress) * clip.length : Time.time - phaseStarted;
                    clip.SampleAnimation(renderer.gameObject, Mathf.Min(seconds, clip.length));
                }
                contactSeconds = Mathf.Max(0, contactSeconds - Time.deltaTime);
            }
        }

        public sealed class CampaignFighter
        {
            private ObjectPlayerCombatTuning tuning => actor.Data.player.combat;
            private const int DodgeSlot = 5;
            private AllinOneManager run;
            private ObjectActor2D actor;
            private ObjectPlayerController2D controller;
            private ObjectPlayerAttack light;
            private float baseReach, baseKnockback, lightUntil = -1, dodgeUntil = -1, jumpUntil = -1;
            private float guardUntil = -1, lastSpeed, chaseRemaining, chaseFacing;
            private int defense, damage, lastAttack = -1, lastStep = -1;
            private bool guarding;
            private bool shiftHeld;
            private CapsuleCollider2D tuckedCollider;
            private Vector2 standingSize, standingOffset;
            private readonly Collider2D[] standingObstacles = new Collider2D[16];
            private float shiftDuration;
            private Key rollKey;
            private readonly PlayerMotionPlayback motion = new PlayerMotionPlayback();
            private readonly Dictionary<Sprite, Vector2[]> footOutlines = new Dictionary<Sprite, Vector2[]>();
            private Vector3 visualFootOffset;
            private readonly Vector2[] bootCandidates = new Vector2[3];
            private readonly float[] bootDistances = new float[3];
            private Transform rollVisual;
            private Quaternion restRotation;
            private float rollStarted, rollDuration, rollDirection;
            private readonly RaycastHit2D[] obstacles = new RaycastHit2D[12];
            public bool IsDodging => controller && controller.isActiveAndEnabled && controller.CurrentAttackIndex == DodgeSlot;
            public int ComboIndex => controller && controller.isActiveAndEnabled && controller.CurrentAttackIndex == 0 ? controller.CurrentComboStep + 1 : 0;
            public event Action<int> StrikeStarted;
            public event Action DodgeStarted;

            private bool CanAct => run && actor && run.Player == actor && !run.BlocksCombatInput && !actor.IsDead &&
                controller && controller.isActiveAndEnabled && Time.timeScale > 0;

            public CampaignFighter(AllinOneManager manager, ObjectActor2D player)
            {
                run = manager;
                actor = player;
                controller = actor.GetComponent<ObjectPlayerController2D>();
            }

            // The authored key identifies the dodge state in ObjectMaker. Only a short release should
            // activate it; the native per-key attack scan sees an unbound slot on this private copy.
            public void PrepareBindings()
            {
                if (!run || run.Player != actor || actor.Data.player.attacks.Count <= DodgeSlot) return;
                var dodge = actor.Data.player.attacks[DodgeSlot];
                if (dodge.key != Key.None) { rollKey = dodge.key; dodge.key = Key.None; }
            }

            private bool TryRoll()
            {
                var dodge = actor.Data.player.attacks[DodgeSlot];
                if (rollKey == Key.None) return false;
                dodge.key = rollKey;
                try
                {
                    bool started = controller.TryStartAttack(DodgeSlot);
                    if (started) TuckForRoll();
                    return started;
                }
                finally { dodge.key = Key.None; }
            }

            private void TuckForRoll()
            {
                float fraction = actor.Data.player.motion?.rollHeightFraction ?? 1f;
                if (tuckedCollider || fraction <= 0 || fraction >= 1 || !(actor.BodyCollider is CapsuleCollider2D capsule)) return;
                standingSize = capsule.size;
                standingOffset = capsule.offset;
                float height = Mathf.Max(standingSize.x, standingSize.y * fraction);
                if (height >= standingSize.y) return;
                tuckedCollider = capsule;
                capsule.size = new Vector2(standingSize.x, height);
                capsule.offset = standingOffset + Vector2.down * ((standingSize.y - height) * .5f);
            }

            private void StandWhenClear()
            {
                if (!tuckedCollider || IsDodging) return;
                var tr = tuckedCollider.transform;
                Vector2 size = Vector2.Scale(standingSize, new Vector2(Mathf.Abs(tr.lossyScale.x), Mathf.Abs(tr.lossyScale.y)));
                var filter = new ContactFilter2D { useTriggers = false };
                filter.SetLayerMask(Physics2D.GetLayerCollisionMask(actor.gameObject.layer));
                var center = (Vector2)tr.TransformPoint(standingOffset) + Vector2.up * .025f;
                int hits = Physics2D.OverlapCapsule(center, size - Vector2.one * .045f, tuckedCollider.direction,
                    tr.eulerAngles.z, filter, standingObstacles);
                for (int i = 0; i < hits; i++)
                {
                    var other = standingObstacles[i];
                    if (other.attachedRigidbody != actor.Body && !other.GetComponentInParent<ObjectActor2D>()) return;
                }
                RestoreStandingSize();
            }

            private void RestoreStandingSize()
            {
                if (!tuckedCollider) return;
                tuckedCollider.size = standingSize;
                tuckedCollider.offset = standingOffset;
                tuckedCollider = null;
            }

            // Called after the campaign equips the actor's private copy of its ObjectMaker definition.
            public void ApplyLoadout(int currentDefense, int lightDamage)
            {
                if (!run || run.Player != actor || actor.Data.player.attacks.Count == 0) return;
                var attack = actor.Data.player.attacks[0];
                if (light != attack)
                {
                    light = attack;
                    baseReach = light.range;
                    baseKnockback = light.knockback;
                }
                defense = currentDefense;
                damage = lightDamage;
                TuneStrike();
                if (guarding) actor.Data.core.defense = int.MaxValue;
            }

            public void Tick()
            {
                // A confirmed hit briefly freezes scaled time; retain the current strike and its input buffer.
                if (Time.timeScale <= 0 && run && !run.BlocksCombatInput && actor && !actor.IsDead && controller.isActiveAndEnabled) return;
                if (!CanAct)
                {
                    ResetAction();
                    return;
                }
                var attacks = actor.Data.player.attacks;
                if (attacks.Count <= DodgeSlot) return;
                if (light == null) ApplyLoadout(actor.Data.core.defense, attacks[0].damage);
                bool nativeStart = Observe();
                var keyboard = Keyboard.current;
                bool pressedLight = keyboard != null && light.key != Key.None && keyboard[light.key].wasPressedThisFrame;
                if (pressedLight && !(nativeStart && ComboIndex > 0))
                    lightUntil = Time.time + tuning.inputBuffer;
                PrepareBindings();
                bool holding = keyboard != null && (keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed);
                bool pressed = keyboard != null && (keyboard.leftShiftKey.wasPressedThisFrame || keyboard.rightShiftKey.wasPressedThisFrame);
                if (pressed && !shiftHeld)
                {
                    shiftDuration = 0;
                    shiftHeld = true;
                }
                else if (shiftHeld)
                {
                    // Measure the physical hold through tiny hit stops and deterministic fixed-rate playback.
                    shiftDuration += Mathf.Max(Time.deltaTime, Time.unscaledDeltaTime);
                }
                if (!holding && shiftHeld && shiftDuration < tuning.sprintHold) dodgeUntil = Time.time + tuning.inputBuffer;
                controller.SetRunInput(holding && shiftHeld && shiftDuration >= tuning.sprintHold);
                if (!holding) shiftHeld = false;
                if (Time.time <= dodgeUntil && TryRoll()) dodgeUntil = -1;
                if (Time.time <= lightUntil && controller.TryStartAttack(0)) lightUntil = -1;
                Observe();
                if (guarding && (!IsDodging || Time.time >= guardUntil)) EndGuard();
                if (rollVisual)
                {
                    float progress = Mathf.Clamp01((Time.time - rollStarted) / rollDuration);
                    rollVisual.localRotation = restRotation * Quaternion.Euler(0, 0,
                        rollDirection * 360f * Mathf.SmoothStep(0, 1, progress));
                    if (progress >= 1 || !IsDodging) EndRoll();
                }

                var jumpKey = actor.Data.player.jumpKey;
                if (keyboard != null && jumpKey != Key.None && keyboard[jumpKey].wasPressedThisFrame &&
                    !controller.IsGrounded && actor.Body.linearVelocity.y < -.01f)
                    jumpUntil = Time.time + tuning.inputBuffer;
                if (Time.time <= jumpUntil && controller.IsGrounded && controller.TryJump()) jumpUntil = -1;
            }

            internal void DrawMotion()
            {
                if (!actor || !controller) return;
                bool rolling = IsDodging;
                bool show = controller.isActiveAndEnabled && !actor.IsDead && (!controller.IsAttacking || rolling);
                if (show && actor.Animator && actor.Animator.isActiveAndEnabled)
                    show = actor.Animator.GetCurrentAnimatorStateInfo(0).shortNameHash != Animator.StringToHash(ObjectAnimatorGraph2D.HitParameter);
                float progress = rolling ? (Time.time - rollStarted) / Mathf.Max(.01f, rollDuration) : tuckedCollider ? .55f : -1;
                motion.Draw(actor.SpriteRenderer, actor.Data.player.motion, controller.IsGrounded,
                    actor.Body.linearVelocity.y, show, progress);
                AlignBoots(actor.SpriteRenderer, show && controller.IsGrounded ? controller.GroundHit : default,
                    actor.Data.player.motion?.soleAdjustment ?? 0);
            }

            // The capsule touches an incline off-center. Bring the painted supporting foot onto
            // that plane without turning the character or changing its collider or trajectory.
            private void AlignBoots(SpriteRenderer renderer, RaycastHit2D support, float limit)
            {
                if (!renderer || renderer.transform == actor.transform) return;
                var artwork = renderer.transform;
                artwork.localPosition -= visualFootOffset;
                visualFootOffset = Vector3.zero;
                if (!support || limit <= 0 || !renderer.sprite || !artwork.parent || support.normal.y < .1f) return;
                var sprite = renderer.sprite;
                if (!footOutlines.TryGetValue(sprite, out var vertices))
                    footOutlines[sprite] = vertices = SoleOutline(sprite);
                for (int i = 0; i < bootDistances.Length; i++) bootDistances[i] = float.PositiveInfinity;
                float gap = float.PositiveInfinity;
                foreach (var vertex in vertices)
                {
                    var p = vertex;
                    if (renderer.flipX) p.x = -p.x;
                    if (renderer.flipY) p.y = -p.y;
                    if (p.y >= 0) continue;
                    Vector2 world = artwork.TransformPoint(p);
                    float height = Vector2.Dot(world - support.point, support.normal) / support.normal.y;
                    int band = p.x < -.15f ? 0 : p.x > .15f ? 2 : 1;
                    if (height < bootDistances[band]) { bootDistances[band] = height; bootCandidates[band] = world; }
                }
                for (int i = 0; i < bootDistances.Length; i++)
                {
                    if (float.IsInfinity(bootDistances[i])) continue;
                    var toe = bootCandidates[i];
                    var surface = Physics2D.Raycast(new Vector2(toe.x, actor.Body.position.y + .6f),
                        Vector2.down, actor.BodyCollider.bounds.size.y + .8f, 1 << support.collider.gameObject.layer);
                    if (surface && surface.normal.y > .35f) gap = Mathf.Min(gap, toe.y - surface.point.y);
                }
                if (float.IsInfinity(gap)) return;
                float offset = Mathf.Clamp(-gap, -limit, limit);
                visualFootOffset = artwork.parent.InverseTransformVector(Vector3.up * offset);
                artwork.localPosition += visualFootOffset;
            }

            private static Vector2[] SoleOutline(Sprite sprite)
            {
                var texture = sprite.texture;
                // Packed or non-readable third-party artwork still uses its authored mesh.
                if (!texture.isReadable || sprite.packed) return sprite.vertices;
                var rect = sprite.rect;
                var pivot = sprite.pivot;
                var points = new List<Vector2>();
                for (int x = 2; x < rect.width; x += 5)
                    for (int y = 0; y < pivot.y; y++)
                    {
                        if (texture.GetPixel((int)rect.x + x, (int)rect.y + y).a < .5f) continue;
                        points.Add((new Vector2(x + .5f, y) - pivot) / sprite.pixelsPerUnit);
                        break;
                    }
                return points.ToArray();
            }

            private bool Observe()
            {
                int attack = controller.CurrentAttackIndex, step = controller.CurrentComboStep;
                if (attack == lastAttack && step == lastStep) return false;
                lastAttack = attack;
                lastStep = step;
                chaseRemaining = 0;
                TuneStrike();
                if (attack == DodgeSlot)
                {
                    guardUntil = Time.time + Mathf.Min(tuning.dodgeProtection, actor.Data.player.attacks[DodgeSlot].activeSeconds);
                    guarding = guardUntil > Time.time;
                    if (guarding) actor.Data.core.defense = int.MaxValue;
                    var dodge = actor.Data.player.attacks[DodgeSlot];
                    rollStarted = Time.time;
                    rollDuration = Mathf.Max(.01f, dodge.inputDelaySeconds + dodge.activeSeconds + dodge.recoverySeconds);
                    if (actor.Data.player.motion?.roll == null && actor.SpriteRenderer && actor.SpriteRenderer.transform != actor.transform)
                    {
                        rollVisual = actor.SpriteRenderer.transform;
                        restRotation = rollVisual.localRotation;
                        rollDirection = actor.IsFacingRight ? -1 : 1;
                        rollDuration = Mathf.Max(.01f, dodge.activeSeconds);
                    }
                    run.EmitGameSignal("Player.Roll", actor.gameObject);
                    DodgeStarted?.Invoke();
                }
                if (attack == 0)
                {
                    AimChase();
                    run.EmitGameSignal("Player.Attack" + (step + 1), actor.gameObject);
                    StrikeStarted?.Invoke(step + 1);
                }
                return true;
            }

            private void TuneStrike()
            {
                if (light == null) return;
                bool finish = ComboIndex == 3;
                light.damage = damage + (finish ? tuning.finisherBonus : 0);
                light.range = baseReach + (finish ? .16f : 0);
                light.knockback = baseKnockback + (finish ? .35f : 0);
            }

            private void AimChase()
            {
                if (tuning.chaseDistance <= 0 || !controller.IsGrounded) return;
                var ownBounds = actor.BodyCollider.bounds;
                chaseFacing = actor.IsFacingRight ? 1 : -1;
                float closest = float.PositiveInfinity;
                var center = ownBounds.center;
                foreach (var collider in Physics2D.OverlapCircleAll(center, light.range + tuning.chaseDistance + ownBounds.extents.x))
                {
                    var target = collider.GetComponentInParent<ObjectActor2D>();
                    if (!target || target.Kind != ObjectKind.Monster || target.IsDead || !target.BodyCollider) continue;
                    var bounds = target.BodyCollider.bounds;
                    if (Mathf.Abs(bounds.center.y - center.y) > (bounds.extents.y + ownBounds.extents.y) * .65f) continue;
                    float forward = (bounds.center.x - center.x) * chaseFacing;
                    if (forward <= 0) continue;
                    float gap = forward - ownBounds.extents.x - bounds.extents.x;
                    if (gap < light.range + tuning.chaseDistance) closest = Mathf.Min(closest, gap);
                }
                if (!float.IsPositiveInfinity(closest))
                    chaseRemaining = Mathf.Clamp(closest - light.range * .55f, 0f, tuning.chaseDistance);
            }

            public void PhysicsTick()
            {
                if (!CanAct || light == null) { lastSpeed = 0; return; }
                StandWhenClear();
                var body = actor.Body;
                var velocity = body.linearVelocity;
                int attack = controller.CurrentAttackIndex;
                if (attack >= 0 && actor.Data.player.attacks[attack].pattern == ObjectPlayerAttackPattern.Dash)
                {
                    lastSpeed = 0;
                    return;
                }
                // Preserve hit-stun and any native attack movement lock.
                if (velocity.x == 0 && Mathf.Abs(controller.MoveInput) > .01f)
                {
                    chaseRemaining = lastSpeed = 0;
                    return;
                }
                float target = velocity.x;
                float rate = target * lastSpeed < 0 || Mathf.Abs(target) < Mathf.Abs(lastSpeed) ? tuning.turnAcceleration : tuning.acceleration;
                lastSpeed = Mathf.MoveTowards(lastSpeed, target, rate * Time.fixedDeltaTime);
                float extra = 0;
                if (chaseRemaining > 0 && attack == 0 && controller.MoveInput * chaseFacing >= 0)
                {
                    float distance = Mathf.Min(chaseRemaining, 4.5f * Time.fixedDeltaTime);
                    var filter = new ContactFilter2D();
                    filter.SetLayerMask(actor.Data.player.groundMask);
                    filter.useTriggers = false;
                    int count = body.Cast(Vector2.right * chaseFacing, filter, obstacles, distance + .02f);
                    for (int i = 0; i < count; i++)
                        if (Mathf.Abs(obstacles[i].normal.x) > .5f)
                            distance = Mathf.Min(distance, Mathf.Max(0, obstacles[i].distance - .02f));
                    extra = chaseFacing * distance / Time.fixedDeltaTime;
                    chaseRemaining -= distance;
                }
                body.linearVelocity = new Vector2(lastSpeed + extra, velocity.y);
            }

            private void EndGuard()
            {
                if (guarding && actor && actor.Data != null) actor.Data.core.defense = defense;
                guarding = false;
            }

            private void EndRoll()
            {
                if (rollVisual) rollVisual.localRotation = restRotation;
                rollVisual = null;
            }

            private void ResetAction()
            {
                EndGuard();
                EndRoll();
                shiftHeld = false;
                if (lastAttack == 0 && light != null)
                {
                    light.damage = damage;
                    light.range = baseReach;
                    light.knockback = baseKnockback;
                }
                lightUntil = dodgeUntil = jumpUntil = -1;
                chaseRemaining = lastSpeed = 0;
                lastAttack = lastStep = -1;
            }

            public void Dispose()
            {
                RestoreStandingSize();
                ResetAction();
                if (actor && actor.SpriteRenderer) actor.SpriteRenderer.transform.localPosition -= visualFootOffset;
                visualFootOffset = Vector3.zero;
            }
        }

        // Run after ObjectMaker movement and the fighter's acceleration, immediately before the physics step.
        private sealed class CampaignTerrainContact
        {
            private readonly ContactPoint2D[] points = new ContactPoint2D[24];
            private ObjectActor2D actor;
            private ContactFilter2D terrain;

            public CampaignTerrainContact(ObjectActor2D player) { actor=player; }

            public void PhysicsTick()
            {
                if (!actor || actor.IsDead || !actor.Body.simulated) return;
                terrain.SetLayerMask(actor.Data.player.groundMask);
                terrain.useTriggers=false;
                var body=actor.Body;
                int count=body.GetContacts(terrain,points);
                var velocity=body.linearVelocity;
                bool ceiling=false, drivingIntoWall=false;
                for(int i=0;i<count;i++)
                {
                    if (!points[i].enabled) continue;
                    Vector2 normal=points[i].normal;
                    if (normal.y < -.65f) ceiling=true;
                    if (Mathf.Abs(normal.x) < .8f || Mathf.Abs(normal.y) > .55f) continue;
                    if (velocity.x*normal.x<0) drivingIntoWall=true;
                }
                if (drivingIntoWall) velocity.x=0;
                if (ceiling && velocity.y>0) velocity.y=0;
                if (velocity!=body.linearVelocity) body.linearVelocity=velocity;
            }
        }

        // The generated ObjectDefinitionSO handles the normal attack, patrol and pursuit.
        // These room-specific attacks need a world object, a timed trajectory or a reinforcement.
        private sealed class CampaignBossCombat
        {
            private readonly BossAttackRules rules;
            private BossSignature technique => rules.technique;
            private GameObject gameObject => actor.gameObject;
            private Transform transform => actor.transform;
            private ObjectActor2D actor;
            private AllinOneManager run;
            private float clock, motionTime, flightTime, direction;
            private bool signalled, struck;
            private ObjectActor2D guard;
            private bool Enraged => actor.CurrentHealthRatio <= .5f;

            public CampaignBossCombat(AllinOneManager manager,ObjectActor2D member,BossAttackRules rules)
            {
                this.rules=rules; actor=member; run=manager; clock=rules.interval;
                actor.Died+=OnDefeat;
            }

            public void Dispose() { if(actor) actor.Died-=OnDefeat; }

            private void OnDefeat(ObjectActor2D caller)
            {
                if (guard) { guard.gameObject.SetActive(false); UnityEngine.Object.Destroy(guard.gameObject); }
            }

            public void PhysicsTick()
            {
                if (!run || run.IsBusy || !actor || actor.IsDead || !actor.Body.simulated || !run.Player || run.Player.IsDead) return;
                Vector2 toHero = run.Player.Body.position - actor.Body.position;
                float dt = Time.fixedDeltaTime;
                if (motionTime > 0)
                {
                    motionTime -= dt;
                    MoveAttack(toHero);
                    return;
                }
                if (Mathf.Abs(toHero.x) > 10f) return;
                clock -= dt;
                if (clock > rules.warning) return;
                if (!signalled)
                {
                    run.EmitGameSignal(technique == BossSignature.CaptainAlert ? "Enemy.Alert" : "Enemy.BossTell",actor.gameObject);
                    signalled = true;
                }
                if (clock > 0) return;
                signalled = false;
                clock = rules.interval * ((technique == BossSignature.FortressRage || technique == BossSignature.BanditCharge) && Enraged ? .62f : 1);
                direction = toHero.x >= 0 ? 1 : -1;
                actor.SetFacing(direction);
                switch (technique)
                {
                    case BossSignature.GunnerMine:
                        PlaceMine();
                        break;
                    case BossSignature.CaptainAlert:
                        if (!guard || guard.IsDead)
                            guard = run.SpawnReinforcement(rules.reinforcement, new Vector2(Mathf.Clamp(actor.Body.position.x - direction * 2,1,run.ActiveStage.width-1),actor.Body.position.y + .45f));
                        break;
                    case BossSignature.CrowDive:
                        struck = false;
                        flightTime = .58f;
                        motionTime = .94f;
                        break;
                    case BossSignature.FortressRage:
                        if (!Enraged)
                        {
                            var delta = toHero.sqrMagnitude > 0 ? toHero.normalized : Vector2.right;
                            ObjectProjectile2D.Spawn(actor, actor.Body.position + delta * .7f, delta * 5.5f, 1, .45f, .2f, 2, new Color(1,.52f,.18f));
                            break;
                        }
                        goto case BossSignature.HeavyCharge;
                    default:
                    case BossSignature.HeavyCharge:
                        struck = false; flightTime = 0; motionTime = Enraged ? .6f : .48f;
                        break;
                }
            }
            private void MoveAttack(Vector2 toHero)
            {
                var velocity = actor.Body.linearVelocity;
                if (technique == BossSignature.CrowDive)
                {
                    flightTime -= Time.fixedDeltaTime;
                    if (flightTime > 0) velocity = new Vector2(direction * 2.2f, flightTime > .3f ? 4.2f : .4f);
                    else velocity = new Vector2(direction * rules.dashSpeed, -6.1f);
                }
                else velocity.x = direction * rules.dashSpeed;
                if (actor.Body.position.x < .8f && direction < 0 || actor.Body.position.x > run.ActiveStage.width-.8f && direction > 0)
                    velocity.x = 0;
                actor.Body.linearVelocity = velocity;
                if (flightTime > 0 || struck || Mathf.Abs(toHero.x)>1.55f || Mathf.Abs(toHero.y)>1.5f) return;
                struck = true;
                run.Player.TryReceiveDamage(new ObjectDamageRequest(2,gameObject,actor.Body.position,.65f,.55f,ObjectDamageCause.Attack));
            }
            private void PlaceMine()
            {
                if (!rules.minePrefab) return;
                Vector2 point = run.Player.Body.position;
                point.x = Mathf.Clamp(point.x, 1, run.ActiveStage.width-1);
                var ground = Physics2D.Raycast(new Vector2(point.x,point.y+.6f),Vector2.down,12,1<<15);
                if (!ground.collider) return;
                var mine = UnityEngine.Object.Instantiate(rules.minePrefab, ground.point+Vector2.up*.33f, Quaternion.identity, transform.parent);
                run.ArmMine(new CampaignMine(run,actor,mine,rules));
            }
        }

        private sealed class CampaignMine
        {
            [Min(.2f)] public float fuse = 1.65f;
            [Min(.1f)] public float radius = 1.95f;
            [Min(1)] public int damage = 2;
            public GameObject gameObject { get; private set; }
            private Transform transform => gameObject.transform;
            private AllinOneManager run;
            private ObjectActor2D owner;
            private SpriteRenderer visual;
            private float age;
            private bool exploded;
            public CampaignMine(AllinOneManager stage,ObjectActor2D source,GameObject instance,BossAttackRules rules)
            {
                run=stage;owner=source;gameObject=instance;visual=instance.GetComponent<SpriteRenderer>();
                fuse=rules.fuse;radius=rules.radius;damage=rules.damage;
            }

            public void Tick()
            {
                if (!run || !owner || owner.IsDead) { UnityEngine.Object.Destroy(gameObject); return; }
                if (run.IsBusy || !run.Player || run.Player.IsDead) return;
                age += Time.deltaTime;
                float t = Mathf.Clamp01(age/fuse);
                if (!exploded)
                {
                    float pulse = (Mathf.Sin(age*(12+t*16))+1)*.5f;
                    visual.color = Color.Lerp(Color.white,new Color(1,.28f,.10f),pulse*t);
                    transform.localScale = Vector3.one*(.61f+.1f*pulse);
                    if (age < fuse) return;
                    exploded = true;
                    if (Vector2.Distance(run.Player.transform.position,transform.position) <= radius)
                        run.Player.TryReceiveDamage(new ObjectDamageRequest(damage,owner.gameObject,transform.position,.65f,.8f,ObjectDamageCause.Attack));
                }
                float burst = (age-fuse)/.18f;
                visual.color = new Color(1,.70f,.15f,1-Mathf.Clamp01(burst));
                transform.localScale = Vector3.one*Mathf.Lerp(1,2.3f,burst);
                if (burst>=1) UnityEngine.Object.Destroy(gameObject);
            }
        }

        private sealed class CampaignTell
        {
            public LineRenderer stroke;
            public Color ready = new Color(1f,.74f,.22f,.9f), imminent = new Color(1f,.95f,.77f);
            private ObjectMonsterBrain2D brain;
            private ObjectActor2D actor;
            private AllinOneManager manager;
            private Transform transform => stroke.transform;
            private bool shown;
            private float since;
            private static float lastSignal;

            public CampaignTell(AllinOneManager manager,ObjectActor2D enemy,LineRenderer line)
            {
                this.manager=manager; actor=enemy; stroke=line;
                brain=actor.GetComponent<ObjectMonsterBrain2D>();
            }
            public bool Alive => stroke && actor;
            public void Draw()
            {
                bool winding = actor && !actor.IsDead && brain && brain.enabled &&
                    brain.State == ObjectBrainState.AttackPrepare && brain.ActiveRule != null;
                if (!winding) { stroke.enabled = false; shown = false; return; }
                if (!shown)
                {
                    shown = true; since = Time.time;
                    var pattern = brain.ActiveRule.settings.attackPattern;
                    if ((pattern == ObjectAttackPattern.HeavySmash || pattern == ObjectAttackPattern.Charge) &&
                        actor.SpriteRenderer.isVisible && Time.unscaledTime - lastSignal > .36f)
                    {
                        lastSignal = Time.unscaledTime;
                        manager.EmitGameSignal("Enemy.HeavyTell",actor.gameObject);
                    }
                }
                int face = actor.IsFacingRight ? 1 : -1;
                float phase = Mathf.Clamp01((Time.time - since) / Mathf.Max(.05f,brain.ActiveRule.settings.prepareSeconds));
                Bounds bounds = actor.BodyCollider.bounds;
                transform.position = bounds.center + new Vector3(face * (bounds.extents.x + .12f), bounds.extents.y * .52f, 0);
                transform.localScale = new Vector3(face * (.85f + .55f * phase), 1.05f, 1);
                stroke.startColor = stroke.endColor = Color.Lerp(ready,imminent,phase*phase);
                stroke.enabled = true;
            }
        }
        #endregion

        #region Camera and interface
        public sealed class CampaignCameraFeel
        {
            public EventSO setup;
            public CanvasGroup speedLines;
            [Min(0)] public float lookAhead = 1.5f, dashZoom = .28f, hitStrength = .115f;
            [Range(0,2)] public float dashTilt = .8f;
            [Range(.04f,.4f)] public float followTime = .12f, hitSeconds = .15f;
            [Range(0,1)] public float streakOpacity = .50f;
            private AllinOneManager run;
            private CampaignSpeedStreak[] strokes;
            private float streamPhase, streamDirection = 1;
            private ObjectActor2D hero;
            private ObjectPlayerController2D controller;
            private CampaignFighter fighter;
            private Vector2 center, smoothVelocity;
            private float baseSize, lead, lean, zoom, impactAge, amplitude;
            private Vector2 hitDirection;
            private bool activeHit;
            public float ForwardOffset => lead;
            public float ImpactWeight => activeHit ? amplitude * Mathf.Clamp01(1f-impactAge/hitSeconds) : 0;

            public CampaignCameraFeel(AllinOneManager manager, Transform rig, EventSO cameraSetup)
            {
                run=manager; setup=cameraSetup;
                speedLines=rig.GetComponentInChildren<CanvasGroup>(true);
                var renderers=speedLines.GetComponentsInChildren<UnityEngine.UI.Image>(true);
                strokes=System.Array.ConvertAll(renderers, i=>new CampaignSpeedStreak(i));
            }

            public void Tune(Func<string,float,float> setting)
            {
                lookAhead = Mathf.Clamp(setting("Campaign.Camera.LookAhead",lookAhead),0,3);
                followTime = Mathf.Clamp(setting("Campaign.Camera.FollowSeconds",followTime),.045f,.4f);
                dashZoom = Mathf.Clamp(setting("Campaign.Camera.DashZoom",dashZoom),0,.65f);
                dashTilt = Mathf.Clamp(setting("Campaign.Camera.DashTilt",dashTilt),0,2);
                hitStrength = Mathf.Clamp(setting("Campaign.Camera.HitStrength",hitStrength),0,.30f);
                hitSeconds = Mathf.Clamp(setting("Campaign.Camera.HitSeconds",hitSeconds),.04f,.35f);
                streakOpacity = Mathf.Clamp01(setting("Campaign.Camera.SpeedLineOpacity",streakOpacity));
            }

            public IEnumerator Initialize(AllinOneManager presentation)
            {
                if (!setup) yield break;
                Tune((key,value) => { presentation.SetGlobals(key,value); return value; });
                while (presentation.IsEventRunning) yield return null;
                presentation.PlayEvent(setup,run.CampaignRoot.gameObject);
                yield return null;
                while (presentation.IsEventRunning) yield return null;
                Tune((key,value) => presentation.GetGlobal<float>(key));
            }

            internal void OnConfirmed(ObjectActor2D target,ObjectDamageResult hit)
            {
                if (!run || run.IsBusy || !hero || !target || !target.transform.IsChildOf(run.CampaignRoot)
                    || hit.AppliedDamage <= 0 || !hit.Request.Source) return;
                var attacker = hit.Request.Source.GetComponentInParent<ObjectActor2D>();
                if (target != hero && attacker != hero) return;
                float horizontal = target.transform.position.x - hit.Request.SourcePosition.x;
                if (Mathf.Abs(horizontal) < .01f) horizontal = hero.IsFacingRight ? 1 : -1;
                hitDirection = new Vector2(Mathf.Sign(horizontal),.33f);
                float scale = target == hero ? 1.1f : hit.IsDead ? 1.35f : .82f + .055f*Mathf.Min(6,hit.AppliedDamage);
                amplitude = Mathf.Max(ImpactWeight,hitStrength*scale);
                impactAge = 0;
                activeHit = true;
            }

            public void Track(Camera view, ObjectActor2D player, CampaignStage stage, bool busy, bool snap)
            {
                if (hero != player || snap)
                {
                    hero = player;
                    controller = hero.GetComponent<ObjectPlayerController2D>();
                    fighter = run.Fighter;
                    if (baseSize <= 0) baseSize = view.orthographicSize;
                    smoothVelocity = Vector2.zero;
                    lead = lean = zoom = amplitude = 0;
                    activeHit = false;
                    if (speedLines) speedLines.alpha = 0;
                    snap = true;
                }
                float dt = Mathf.Min(Time.captureDeltaTime > 0 ? Time.captureDeltaTime : Time.unscaledDeltaTime,.05f);
                float vx = hero.Body.linearVelocity.x;
                bool driving = !busy && !hero.IsDead && Mathf.Abs(vx) > .25f;
                int attack = controller.CurrentAttackIndex;
                bool dashSkill = controller.IsAttacking && attack >= 0 && attack < hero.Data.player.attacks.Count &&
                    hero.Data.player.attacks[attack].pattern == ObjectPlayerAttackPattern.Dash;
                bool dash = driving && (fighter != null && fighter.IsDodging || dashSkill);
                bool travel = driving && (dash || Mathf.Abs(controller.MoveInput) > .05f && Mathf.Sign(vx)==Mathf.Sign(controller.MoveInput));
                bool running = travel && controller.IsRunning;
                float desiredLead = !travel ? 0 : Mathf.Sign(vx) * lookAhead * (dash ? 1.75f : running ? 1.38f : 1f);
                bool reversing = travel && lead * desiredLead < 0;
                lead = Blend(lead,desiredLead,dt,reversing ? .07f : travel ? .13f : .35f);
                lean = Blend(lean,dash ? -Mathf.Sign(vx)*dashTilt : 0,dt,dash ? .045f : .16f);
                zoom = Blend(zoom,dash ? dashZoom : running ? dashZoom*.25f : 0,dt,dash ? .06f : .23f);
                if (speedLines)
                {
                    speedLines.alpha=Blend(speedLines.alpha,streakOpacity*(dash ? 1f : running ? .23f : 0),dt,dash ? .045f : .11f);
                    if (speedLines.alpha>.005f)
                    {
                        if (travel) streamDirection=Mathf.Sign(vx);
                        streamPhase=Mathf.Repeat(streamPhase+dt*(dash?3.1f:1.3f),1);
                        foreach (var stroke in strokes) stroke.Stream(streamPhase,streamDirection,dash ? 54 : 29);
                    }
                }
                view.orthographicSize = baseSize + zoom;
                view.transform.rotation = Quaternion.Euler(0,0,lean);
                float angle = Mathf.Abs(lean)*Mathf.Deg2Rad;
                float halfY = view.orthographicSize;
                float halfX = halfY * view.aspect;
                float marginX = halfX*Mathf.Cos(angle)+halfY*Mathf.Sin(angle);
                float marginY = halfX*Mathf.Sin(angle)+halfY*Mathf.Cos(angle);
                Vector2 pos = hero.transform.position;
                Vector2 target = new Vector2(BoundedX(pos.x+lead,marginX,stage.width), Mathf.Max(marginY,pos.y+1.48f));
                center = snap ? target : Vector2.SmoothDamp(center,target,ref smoothVelocity,followTime,Mathf.Infinity,dt);
                Vector2 offset = Vector2.zero;
                if (activeHit)
                {
                    float t = impactAge / hitSeconds;
                    float wave = Mathf.Cos(t*Mathf.PI*2.1f) * (1-t)*(1-t);
                    offset = hitDirection * (amplitude*wave);
                    impactAge += dt;
                    if (impactAge >= hitSeconds) activeHit = false;
                }
                view.transform.position = new Vector3(BoundedX(center.x+offset.x,marginX,stage.width),
                    Mathf.Max(marginY-.07f,center.y+offset.y),-10);
            }

            private static float BoundedX(float x,float margin,float width)
                => 2*margin >= width ? width*.5f : Mathf.Clamp(x,margin,width-margin);
            private static float Blend(float current,float target,float dt,float seconds)
                => Mathf.Lerp(current,target,1-Mathf.Exp(-dt/seconds));
        }

        private sealed class CampaignSpeedStreak
        {
            private readonly Image image;
            private readonly Vector2 rest;
            private readonly float offset;
            public CampaignSpeedStreak(Image image)
            {
                this.image=image; rest=image.rectTransform.anchoredPosition;
                offset=image.transform.GetSiblingIndex()*.213f;
            }
            public void Stream(float phase,float direction,float travel)
            {
                float t=Mathf.Repeat(phase+offset,1);
                image.rectTransform.anchoredPosition=rest+Vector2.left*(direction*(t-.5f)*travel);
                image.canvasRenderer.SetAlpha(Mathf.Sin(Mathf.PI*t));
            }
        }

        public sealed class CampaignSatchel
        {
            [Serializable]
            private sealed class Progress
            {
                public int level = 1, xp, points, gold, kills;
                public int[] stats = new int[4];
                // Zero means unowned; one means an unenhanced piece.
                public int[] gear = new int[20];
                public int[] equipped = { -1, -1, -1, -1 };
                public int[] stock = { 2, 1, 1 };
                public int[] quick = { 0, 1, 2 };
                public int[] skills = { 1, 2, 3, 4 };
                public int[] skillRanks = new int[4];

                public bool IsValid => level >= 1 && gold >= 0 && stats?.Length == 4 &&
                    gear?.Length == 20 && equipped?.Length == 4 && stock?.Length == 3 &&
                    IsPermutation(quick, 0, 3) && IsPermutation(skills, 1, 4) && skillRanks?.Length == 4;
                private static bool IsPermutation(int[] list, int first, int count)
                {
                    if (list == null || list.Length != count) return false;
                    int bits = 0;
                    foreach (int id in list)
                    {
                        if (id < first || id >= first + count) return false;
                        bits |= 1 << (id - first);
                    }
                    return bits == (1 << count) - 1;
                }
            }

            private enum Page { Gear, Growth, Skills, Supplies, Shop }
            private const string SaveKey = "Dotorious.Campaign.Satchel.1";
            private static readonly string[] Slots = { "모자", "허리띠", "팔보호대", "목걸이" };
            private static readonly string[] Stats = { "힘", "생명", "민첩", "행운" };
            private static readonly string[] Growth = { "모든 공격 피해 +1", "최대 체력 증가", "이동 속도 증가", "전리품 골드 증가" };
            private static readonly string[] Help = {
                "왼쪽에서 장비를 눌러 교체하거나 벗고, 오른쪽에서 장착한 장비를 강화하세요.",
                "레벨을 올리면 성장 포인트가 생깁니다. 원하는 능력치를 선택하세요.",
                "Z 3연타 · X 투척 · Shift 짧게 회피 / 길게 달리기",
                "왼쪽에서 소모품을 사용하고, 오른쪽에서 1·2·3 슬롯의 배치를 바꾸세요.",
                "몬스터를 정리한 일반 지역에서 거래할 수 있습니다."
            };
            public CampaignEconomy economy;
            public EventSO economySetup;
            public CampaignSatchelView view;
            private AllinOneManager run;
            private ObjectActor2D hero;
            private ObjectDefinitionData basis;
            private ObjectPlayerController2D controller;
            private Progress state;
            private Page page;
            private int cursor = -1;
            private bool shown, shopping;
            private bool initializedEconomy, newSatchel = true;
            private CampaignEconomy runtimeEconomy;
            private float strengthTime, hasteTime, messageUntil;
            private string message = "";
            public int Level => state.level;
            public int Gold => state.gold;
            public static void ResetProgress() => PlayerPrefs.DeleteKey(SaveKey);

            public CampaignSatchel(AllinOneManager manager, CampaignGameEvent rules, CampaignSatchelView bindings)
            {
                run = manager;
                economy = rules.economy;
                economySetup = rules.economySetup;
                view = bindings;
                state = new Progress { gold = economy.startingGold };
                if (PlayerPrefs.HasKey(SaveKey))
                {
                    try
                    {
                        var record = JsonUtility.FromJson<Progress>(PlayerPrefs.GetString(SaveKey));
                        if (record != null && record.IsValid) { state = record; newSatchel = false; }
                    }
                    catch (ArgumentException) { }
                }
                int throwSlot = Array.IndexOf(state.skills, 3);
                (state.skills[2], state.skills[throwSlot]) = (state.skills[throwSlot], state.skills[2]);
                view.modal.SetActive(false);
                view.UseKeyboard();
                run.EnemyDefeated += Reward;
            }

            public IEnumerator InitializeEconomy(AllinOneManager presentation)
            {
                if (initializedEconomy) yield break;
                initializedEconomy = true;
                runtimeEconomy = UnityEngine.Object.Instantiate(economy);
                economy = runtimeEconomy;
                foreach (var rule in economy.DefaultRules())
                {
                    if (rule.valueType == EventSO.ValueType.Float) presentation.SetGlobals(rule.ValueName,rule.floatValue);
                    else presentation.SetGlobals(rule.ValueName,rule.intValue);
                }
                if (economySetup)
                {
                    while (presentation.IsEventRunning) yield return null;
                    presentation.PlayEvent(economySetup,run.CampaignRoot.gameObject);
                    while (presentation.IsEventRunning) yield return null;
                }
                economy.ResolveRules((key,_) => presentation.GetGlobal<int>(key),(key,_) => presentation.GetGlobal<float>(key));
                if (newSatchel) state.gold = economy.startingGold;
            }

            public void Dispose()
            {
                if (run) run.EnemyDefeated -= Reward;
                if (runtimeEconomy) UnityEngine.Object.Destroy(runtimeEconomy);
            }
            public void Tick()
            {
                if (!run.Player) return;
                if (hero != run.Player)
                {
                    hero = run.Player;
                    // AllinOneManager owns and has already assigned a fresh runtime definition for this room.
                    basis = hero.Data.Clone();
                    controller = hero.GetComponent<ObjectPlayerController2D>();
                    strengthTime = hasteTime = 0;
                    ApplyStats();
                    hero.RestoreFullHealth();
                    Publish();
                    Render();
                }
                if (message.Length != 0 && Time.unscaledTime >= messageUntil)
                {
                    message = "";
                    view.toast.text = view.status.text = "";
                }
                bool visibleHud = !shown && !run.IsBusy && !hero.IsDead;
                if (view.hud.activeSelf != visibleHud) view.hud.SetActive(visibleHud);
                var keyboard = Keyboard.current;
                if (keyboard != null && (keyboard.iKey.wasPressedThisFrame ||
                    (shown && keyboard.escapeKey.wasPressedThisFrame))) { Toggle(); return; }
                if (shown) { if (keyboard != null) Navigate(keyboard); return; }
                if (run.IsBusy || !controller.isActiveAndEnabled || hero.IsDead) return;
                if (keyboard != null)
                {
                    if (keyboard.digit1Key.wasPressedThisFrame) Use(state.quick[0]);
                    if (keyboard.digit2Key.wasPressedThisFrame) Use(state.quick[1]);
                    if (keyboard.digit3Key.wasPressedThisFrame) Use(state.quick[2]);
                }
                bool expired = TickBuff(ref strengthTime);
                expired |= TickBuff(ref hasteTime);
                if (expired) ApplyStats();
            }

            private static bool TickBuff(ref float remaining)
            {
                if (remaining <= 0) return false;
                remaining = Mathf.Max(0, remaining - Time.deltaTime);
                return remaining == 0;
            }
            private void Toggle()
            {
                if (!hero || hero.IsDead || (!shown && run.IsBusy)) return;
                if (!shown) shopping = run.CanShop;
                shown = !shown;
                run.SetInventoryOpen(shown);
                view.modal.SetActive(shown);
                view.hud.SetActive(!shown);
                if (shown) { cursor = -1; Render(); }
            }

            private void Navigate(Keyboard keys)
            {
                if (keys.xKey.wasPressedThisFrame)
                {
                    if (cursor < 0) Toggle();
                    else { cursor = -1; Render(); }
                    return;
                }
                int horizontal = (keys.rightArrowKey.wasPressedThisFrame ? 1 : 0) - (keys.leftArrowKey.wasPressedThisFrame ? 1 : 0);
                int vertical = (keys.downArrowKey.wasPressedThisFrame ? 1 : 0) - (keys.upArrowKey.wasPressedThisFrame ? 1 : 0);
                bool confirm = keys.zKey.wasPressedThisFrame;
                if (cursor < 0)
                {
                    if (horizontal != 0)
                        page = (Page)(((int)page + horizontal + view.tabs.Length) % view.tabs.Length);
                    else if (vertical > 0 || confirm)
                        cursor = Array.FindIndex(view.cards, card => card.gameObject.activeSelf);
                }
                else if (confirm)
                {
                    if (view.cards[cursor].IsInteractable()) HandleCard(cursor);
                }
                else if (vertical < 0 && cursor % 4 == 0) cursor = -1;
                else
                {
                    int next = horizontal != 0 ? Mathf.Clamp(cursor / 4 + horizontal, 0, 1) * 4 + cursor % 4 :
                        cursor / 4 * 4 + Mathf.Clamp(cursor % 4 + vertical, 0, 3);
                    if (view.cards[next].gameObject.activeSelf) cursor = next;
                }
                if (horizontal != 0 || vertical != 0 || confirm) Render();
            }
            private int NeededXP => economy.firstLevelExperience + economy.extraExperiencePerLevel * (state.level - 1);
            private int GearPower(int slot)
            {
                int id = state.equipped[slot];
                return id >= 0 && id < state.gear.Length ? id / 4 + state.gear[id] : 0;
            }
            private void ApplyStats()
            {
                var data = hero.Data;
                data.core.maxHealth = basis.core.maxHealth + state.stats[1] * economy.healthPerPoint + GearPower(1) * 2;
                data.core.defense = basis.core.defense + (GearPower(0) + 1) / 2;
                data.core.moveSpeed = basis.core.moveSpeed + state.stats[2] * economy.speedPerPoint +
                    GearPower(3) * 0.08f + (hasteTime > 0 ? 1.25f : 0);
                int damage = state.stats[0] + GearPower(2) + (strengthTime > 0 ? 3 : 0);
                data.core.attackPower = basis.core.attackPower + damage;
                for (int i = 0; i < data.player.attacks.Count; i++)
                    data.player.attacks[i].damage = basis.player.attacks[i].damage == 0 ? 0 :
                        basis.player.attacks[i].damage + damage + (i > 0 && i <= 4 ? state.skillRanks[i - 1] : 0);
                run.Fighter?.ApplyLoadout(data.core.defense, data.player.attacks[0].damage);
                for (int slot = 0; slot < 4; slot++)
                    data.player.attacks[state.skills[slot]].key = basis.player.attacks[slot + 1].key;
                if (hero.CurrentHealth > hero.MaxHealth) hero.RestoreFullHealth();
            }
            public void CollectBoardReward(int amount)
            {
                state.gold += amount;
                Store("도토리 +" + amount);
            }
            private void Reward(ObjectActor2D defeated)
            {
                int chapter = Mathf.Clamp(run.Chapter, 1, 5);
                int xp = economy.enemyXP + chapter * economy.xpPerChapter + Mathf.Min(25, defeated.MaxHealth / 2);
                int gold = economy.enemyGold + chapter * economy.goldPerChapter + state.stats[3] + GearPower(3);
                bool boss = run.IsBossActor(defeated);
                if (boss) { xp *= economy.bossXPMultiplier; gold *= economy.bossGoldMultiplier; }
                state.kills++;
                state.gold += gold; state.xp += xp;
                string result = "+" + gold + " 골드   +" + xp + " 경험치";
                while (state.xp >= NeededXP)
                {
                    state.xp -= NeededXP;
                    state.level++; state.points++;
                    result += "   ·   레벨 " + state.level + "  성장 +1";
                }
                if (boss || state.kills % Mathf.Max(1, economy.gearDropInterval) == 0)
                {
                    int drop = (chapter - 1) * 4 + (state.kills / Mathf.Max(1, economy.gearDropInterval) + chapter - 1) % 4;
                    if (state.gear[drop] == 0)
                    {
                        state.gear[drop] = 1;
                        if (state.equipped[drop % 4] < 0) state.equipped[drop % 4] = drop;
                        result += "   ·   " + economy.gearNames[drop];
                    }
                    else { state.gold += 4 + chapter; result += "   ·   중복 장비 환전 +" + (4 + chapter); }
                }
                if (state.kills % 4 == 0) { state.stock[0]++; result += "   ·   " + economy.potionNames[0]; }
                Store(result);
            }
            private void Use(int item)
            {
                if (state.stock[item] <= 0) { Notice("소지한 " + economy.potionNames[item] + "이 없습니다."); return; }
                if (item == 0)
                {
                    if (hero.CurrentHealth >= hero.MaxHealth) { Notice("이미 체력이 가득합니다."); return; }
                    hero.RestoreFullHealth();
                }
                if (item == 1) strengthTime = economy.effectSeconds;
                if (item == 2) hasteTime = economy.effectSeconds;
                state.stock[item]--;
                Store(economy.potionNames[item] + " 사용");
            }
            private void Publish()
            {
                var globals = AllinOneManager.Instance;
                if (!globals) return;
                globals.SetGlobals("Campaign.Level", state.level);
                globals.SetGlobals("Campaign.Experience", state.xp);
                globals.SetGlobals("Campaign.Gold", state.gold);
                globals.SetGlobals("Campaign.StatPoints", state.points);
                for (int i = 0; i < 3; i++) globals.SetGlobals("Campaign.Item" + (i + 1), state.stock[state.quick[i]]);
            }
            private void Notice(string text)
            {
                message = text; messageUntil = Time.unscaledTime + 4;
                view.toast.text = view.status.text = message;
            }
            private void Store(string text)
            {
                PlayerPrefs.SetString(SaveKey, JsonUtility.ToJson(state));
                PlayerPrefs.Save();
                ApplyStats();
                Publish();
                Notice(text);
                Render();
            }
            private int UpgradeCost(int id) => economy.upgradeBaseCost * state.gear[id] * (1 + id / 4);
            private int SkillCost(int skill) => economy.skillBasePrice * (state.skillRanks[skill - 1] + 1);
            private string GearName(int id) => id < 0 ? "비어 있음" :
                economy.gearNames[id] + (state.gear[id] > 1 ? " +" + (state.gear[id] - 1) : "");
            private static void SwapNext(int[] values, int i)
            {
                int next = (i + 1) % values.Length;
                (values[i], values[next]) = (values[next], values[i]);
            }
            private void HandleCard(int i)
            {
                if (!shown || !hero || hero.IsDead) return;
                if (page == Page.Gear && i < 4)
                {
                    int current = state.equipped[i];
                    int next = current < 0 ? i : current + 4;
                    while (next < 20 && state.gear[next] == 0) next += 4;
                    state.equipped[i] = next < 20 ? next : -1;
                    Store(Slots[i] + "  ·  " + GearName(state.equipped[i]));
                }
                else if (page == Page.Gear)
                {
                    int id = state.equipped[i - 4];
                    if (id < 0) return;
                    int rank = state.gear[id] - 1;
                    if (rank >= economy.upgradeChance.Length || !Pay(UpgradeCost(id))) return;
                    bool success = UnityEngine.Random.Range(0, 100) < economy.upgradeChance[rank];
                    if (success) state.gear[id]++;
                    Store(success ? "강화 성공  ·  " + GearName(id) : "강화 실패  ·  현재 장비를 유지합니다.");
                }
                else if (page == Page.Growth && state.points > 0)
                {
                    state.points--; state.stats[i]++; Store(Stats[i] + " +1");
                }
                else if (page == Page.Skills && i < 4)
                {
                    if (i == 2) return;
                    int next = (i + 1) % 4;
                    if (next == 2) next++;
                    (state.skills[i], state.skills[next]) = (state.skills[next], state.skills[i]);
                    Store("스킬 배치를 바꿨습니다.");
                }
                else if (page == Page.Skills)
                {
                    int skill = state.skills[i - 4];
                    if (state.skillRanks[skill - 1] >= 5 || !Pay(SkillCost(skill))) return;
                    state.skillRanks[skill - 1]++; Store(basis.player.attacks[skill].displayName + " 강화");
                }
                else if (page == Page.Supplies && i < 3) Use(i);
                else if (page == Page.Supplies)
                {
                    SwapNext(state.quick, i - 4); Store("소모품 배치를 바꿨습니다.");
                }
                else if (page == Page.Shop && shopping)
                {
                    if (i < 3)
                    {
                        if (!Pay(economy.potionPrices[i])) return;
                        state.stock[i]++; Store(economy.potionNames[i] + " 구매");
                    }
                    else if (i == 3)
                    {
                        int gear = NextShopGear();
                        if (gear < 0 || !Pay(economy.gearBasePrice * (1 + gear / 4))) return;
                        state.gear[gear] = 1; Store(GearName(gear) + " 구매");
                    }
                    else if (state.stock[i - 4] > 0)
                    {
                        int item = i - 4;
                        state.stock[item]--; state.gold += Mathf.Max(1, economy.potionPrices[item] / 2);
                        Store(economy.potionNames[item] + " 판매");
                    }
                }
            }
            private bool Pay(int price)
            {
                if (state.gold < price) { Notice("골드가 부족합니다."); return false; }
                state.gold -= price; return true;
            }
            private int NextShopGear()
            {
                int first = 4 * (Mathf.Clamp(run.Chapter, 1, 5) - 1);
                for (int i = first; i < first + 4; i++) if (state.gear[i] == 0) return i;
                return -1;
            }
            private string PotionEffect(int i)
            {
                if (i == 0) return "체력 전부 회복";
                return (i == 1 ? "공격 피해 +3" : "이동 속도 +1.25") + "  ·  " + economy.effectSeconds + "초";
            }
            private void Render()
            {
                view.quickBar.text = "Lv. " + state.level + "   ·   " + state.gold + " G     " +
                    "1  " + economy.potionNames[state.quick[0]] + " ×" + state.stock[state.quick[0]] + "     " +
                    "2  " + economy.potionNames[state.quick[1]] + " ×" + state.stock[state.quick[1]] + "     " +
                    "3  " + economy.potionNames[state.quick[2]] + " ×" + state.stock[state.quick[2]];
                if (!shown) return;
                view.SelectTab((int)page);
                view.summary.text = "Lv. " + state.level + "     경험치 " + state.xp + " / " + NeededXP +
                    "     성장 " + state.points + "     보유 " + state.gold + " G";
                view.help.text = "방향키 선택  ·  Z 결정  ·  X 뒤로     " + Help[(int)page];
                view.status.text = message;
                if (page == Page.Gear)
                {
                    for (int i = 0; i < 4; i++)
                    {
                        int id = state.equipped[i], count = 0;
                        for (int j = i; j < 20; j += 4) if (state.gear[j] > 0) count++;
                        view.SetCard(i,i,Slots[i]+"  ·  "+GearName(id),"보유 "+count+"종   ·   장착 변경", count>0);
                        int rank = id >= 0 ? state.gear[id]-1 : 0;
                        bool can = id >= 0 && rank < economy.upgradeChance.Length;
                        view.SetCard(i+4,i,Slots[i]+" 강화", can ? UpgradeCost(id)+" G   ·   성공 "+economy.upgradeChance[rank]+"%" : id < 0 ? "장비를 먼저 착용하세요" : "최대 강화", can);
                    }
                }
                if (page == Page.Growth)
                {
                    for(int i=0;i<4;i++) view.SetCard(i,i,Stats[i]+"  "+state.stats[i],Growth[i] + "   ·   1 포인트",state.points>0);
                    int equippedDefense = basis.core.defense + (GearPower(0) + 1) / 2;
                    view.help.text += "   현재 체력 "+hero.MaxHealth+"  /  방어 "+equippedDefense+"  /  이동 "+hero.Data.core.moveSpeed.ToString("0.0");
                }
                if (page == Page.Skills)
                {
                    for(int i=0;i<4;i++)
                    {
                        int skill=state.skills[i], rank=state.skillRanks[skill-1];
                        var attack=hero.Data.player.attacks[skill];
                        view.SetCard(i,skill-1,attack.key+"  ·  "+attack.displayName,"피해 "+attack.damage+
                            (i == 2 ? "   ·   X 투척 고정" : "   ·   다음 슬롯과 교환"), i != 2);
                        view.SetCard(i+4,skill-1,attack.displayName+" +"+rank,rank<5?"위력 +1   ·   "+SkillCost(skill)+" G":"최대 강화",rank<5);
                    }
                }
                if (page == Page.Supplies)
                    for(int i=0;i<3;i++)
                    {
                        view.SetCard(i,i+4,economy.potionNames[i]+" ×"+state.stock[i],PotionEffect(i),state.stock[i]>0);
                        int item=state.quick[i];
                        view.SetCard(i+4,item+4,"슬롯 "+(i+1)+"   "+economy.potionNames[item],"다음 슬롯과 교환");
                    }
                if (page == Page.Shop && shopping)
                {
                    for(int i=0;i<3;i++)
                    {
                        view.SetCard(i,i+4,economy.potionNames[i]+" 구매",economy.potionPrices[i]+" G    ·    "+PotionEffect(i));
                        view.SetCard(i+4,i+4,economy.potionNames[i]+" 판매",Mathf.Max(1,economy.potionPrices[i]/2)+" G    ·    보유 "+state.stock[i],state.stock[i]>0);
                    }
                    int item=NextShopGear();
                    view.SetCard(3,item<0?7:item%4,item<0?"장비 품절":GearName(item)+" 구매",item<0?"이 지역의 장비를 모두 모았습니다":economy.gearBasePrice*(1+item/4)+" G",item>=0);
                }
                view.FocusCard(cursor);
            }
        }

        public sealed class CampaignSatchelView
        {
            private Transform root;
            public Button open, close;
            public GameObject modal, hud;
            public Text summary, help, status, toast, quickBar;
            public Button[] tabs, cards;
            public Image[] cardIcons;
            public Text[] cardNames, cardDetails;
            public Sprite[] icons;
            public int CurrentTab { get; private set; }
            public int FocusedCard { get; private set; } = -1;

            public CampaignSatchelView(Transform root, Sprite[] icons)
            {
                this.root=root; this.icons=icons;
                hud=root.Find("빠른 슬롯").gameObject;
                open=hud.transform.Find("가방 열기").GetComponent<Button>();
                quickBar=hud.transform.Find("소지품/슬롯과 수량").GetComponent<Text>();
                toast=hud.transform.Find("전리품").GetComponent<Text>();
                modal=root.Find("가방 화면").gameObject;
                var panel=modal.transform.Find("가방");
                close=panel.Find("가방 닫기").GetComponent<Button>();
                summary=panel.Find("여정 수치").GetComponent<Text>();
                help=panel.Find("사용 안내").GetComponent<Text>();
                status=panel.Find("결과").GetComponent<Text>();
                var labels=new[]{"장비","성장","기술","소모품","상점"};
                tabs=System.Array.ConvertAll(labels,n=>panel.Find(n).GetComponent<Button>());
                cards=new Button[8]; cardIcons=new Image[8];cardNames=new Text[8];cardDetails=new Text[8];
                for(int i=0;i<cards.Length;i++)
                {
                    var card=panel.Find("항목 "+(i+1));
                    cards[i]=card.GetComponent<Button>();
                    cardIcons[i]=card.Find("그림").GetComponent<Image>();
                    cardNames[i]=card.Find("항목 이름").GetComponent<Text>();
                    cardDetails[i]=card.Find("효과와 가격").GetComponent<Text>();
                }
            }
            public void UseKeyboard()
            {
                foreach (var graphic in root.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
                foreach (var button in root.GetComponentsInChildren<Button>(true))
                {
                    button.navigation = new Navigation { mode = Navigation.Mode.None };
                    button.transition = Selectable.Transition.None;
                }
                close.GetComponentInChildren<Text>(true).text = "닫기   I";
            }

            public void FocusCard(int index)
            {
                FocusedCard = index;
                for (int i = 0; i < cards.Length; i++)
                {
                    cards[i].targetGraphic.color = i == index ? new Color32(111,80,38,255) : new Color32(54,47,39,255);
                    cardNames[i].color = cards[i].interactable ? new Color32(245,233,203,255) : new Color32(167,156,137,255);
                    if (i == index) cardNames[i].text = "▶ " + cardNames[i].text;
                }
            }

            public void SetCard(int index, int icon, string name, string detail, bool available = true)
            {
                var button = cards[index];
                button.gameObject.SetActive(true);
                button.interactable = available;
                cardIcons[index].sprite = icons[icon];
                cardNames[index].text = name;
                cardDetails[index].text = detail;
            }

            public void SelectTab(int index)
            {
                CurrentTab = index;
                for (int i = 0; i < tabs.Length; i++)
                    tabs[i].targetGraphic.color = i == index
                        ? new Color32(110, 80, 38, 255)
                        : new Color32(56, 50, 39, 255);
                foreach (var button in cards) button.gameObject.SetActive(false);
            }
        }

        private sealed class CampaignPauseMenu
        {
            public GameObject panel;
            public Button resume, title;
            private AllinOneManager run;
            private int selected;
            private CursorLockMode previousLock;
            private bool previousCursor;
            private bool paused;

            public CampaignPauseMenu(AllinOneManager manager, GameObject root)
            {
                run=manager; panel=root.transform.Find("메뉴 배경").gameObject;
                resume=panel.transform.Find("계속하기").GetComponent<Button>(); title=panel.transform.Find("타이틀로").GetComponent<Button>();
                resume.onClick.AddListener(Close);
                title.onClick.AddListener(Leave);
                panel.SetActive(false);
            }
            public void Tick()
            {
                var key=Keyboard.current;
                if(key==null || !run) return;
                if(!paused)
                {
                    if(key.escapeKey.wasPressedThisFrame && !run.IsBusy && run.Player && !run.Player.IsDead &&
                        !(AllinOneManager.Instance && AllinOneManager.Instance.IsEventRunning) && Mathf.Approximately(Time.timeScale,1f))
                    {
                        previousLock=Cursor.lockState; previousCursor=Cursor.visible;
                        run.SetInventoryOpen(true); Time.timeScale=0; paused=true;
                        Cursor.lockState=CursorLockMode.None; Cursor.visible=true;
                        panel.SetActive(true); Pick(0);
                    }
                    return;
                }
                if(key.escapeKey.wasPressedThisFrame || key.xKey.wasPressedThisFrame) { Close();return; }
                if(key.upArrowKey.wasPressedThisFrame || key.downArrowKey.wasPressedThisFrame)Pick(1-selected);
                if(key.zKey.wasPressedThisFrame){ if(selected==0)Close();else Leave(); }
            }
            private void Pick(int value)
            {
                selected=value;
                if(EventSystem.current)EventSystem.current.SetSelectedGameObject((value==0?resume:title).gameObject);
            }
            private void Close()
            {
                if(!paused)return;
                paused=false; Time.timeScale=1; Cursor.lockState=previousLock;Cursor.visible=previousCursor;
                panel.SetActive(false);run.SetInventoryOpen(false);
            }
            private void Leave() { if(paused){Close();run.ReturnToTitle();} }
            public void Dispose() { if(paused){Time.timeScale=1;Cursor.lockState=previousLock;Cursor.visible=previousCursor;} }
        }
        #endregion

        #region Presentation signals
        private ObjectActor2D previousAudioActor;
        private Object lastAudioRoom;
        private int currentChapter, currentTrack = int.MinValue, currentPulse=-1;
        private bool combatWasActive, footSide, groundedBefore;
        private float airborneFor, stepDistance, actorX;

        public void EmitGameSignal(string signal, GameObject source) => EmitSignal(GameplayBindings,signal,source);

        private void UpdateCampaignAudio()
        {
            if (!ActiveStage || !Player || !PresentationSettings) {
                if (previousAudioActor || currentChapter!=0) {
                    if (!introBody) EmitGameSignal("Music.Stop",gameObject);
                    EmitGameSignal("Pulse.Stop",gameObject);
                    previousAudioActor=null; lastAudioRoom=null; currentChapter=0; currentTrack=int.MinValue; currentPulse=-1;
                }
                return;
            }
            int chapter = ActiveStage.chapter;
            int ending = EndingMusic;
            bool fighting = LivingCount > 0;
            bool newRoom = ActiveStage != lastAudioRoom;
            bool boss = IsBossFight && (!IsBusy || (!newRoom && currentTrack==-chapter));
            int track = ending>0 ? 10+ending : boss ? -chapter : chapter;
            if (currentTrack!=track) {
                EmitGameSignal(ending>0 ? "Ending."+ending : boss ? "Boss."+chapter : "Chapter."+chapter,Player.gameObject);
                currentTrack=track;
            }
            int pulse = fighting && !IsBusy && !boss && ending==0 && chapter<=4 ? chapter : 0;
            if (currentPulse!=pulse) { EmitGameSignal(pulse==0?"Pulse.Stop":"Pulse."+pulse,Player.gameObject); currentPulse=pulse; }
            if (!newRoom && combatWasActive && !fighting && !ActiveStage.IsSummit) EmitGameSignal("Room.Clear",Player.gameObject);
            combatWasActive=fighting; lastAudioRoom=ActiveStage; currentChapter=chapter;
            var control=Player.GetComponent<ObjectPlayerController2D>();
            if (!control) return;
            float x=Player.Body.position.x;
            bool grounded=control.IsGrounded;
            if (previousAudioActor!=Player || newRoom) {
                previousAudioActor=Player; actorX=x; stepDistance=airborneFor=0; groundedBefore=grounded;
            }
            float travelled=Mathf.Abs(x-actorX); actorX=x;
            if (Player.IsDead || IsBusy) { stepDistance=airborneFor=0; groundedBefore=grounded; return; }
            if (!grounded) airborneFor+=Time.deltaTime;
            if (grounded && !groundedBefore && airborneFor>.065f && Player.Body.linearVelocity.y<=1f) EmitGameSignal("Player.Land",Player.gameObject);
            if (grounded) airborneFor=0;
            groundedBefore=grounded;
            if (!grounded || travelled>=1.75f || (Fighter!=null && Fighter.IsDodging)) return;
            float stride=Mathf.Max(.05f,control.IsRunning ? PresentationSettings.runStride : PresentationSettings.walkStride);
            stepDistance+=travelled;
            if (stepDistance<stride) return;
            stepDistance%=stride; footSide=!footSide;
            EmitGameSignal("Foot."+chapter+(footSide?".Left":".Right"),Player.gameObject);
        }
        #endregion

        #region Opening and title
        private GamePresentationSO PresentationSettings => GameplayBindings as GamePresentationSO;
        private Scene openingScene;
        private Transform introVisual, introBackdrop;
        private Camera introCamera;
        private Rigidbody2D introBody;
        private Animator introAnimator;
        private SpriteRenderer introMotionRenderer;
        private Transform introRoute;
        private readonly RaycastHit2D[] introFloorHits = new RaycastHit2D[16];
        private PlayerMotionPlayback introMotion;
        private float introRollDuration;
        private Button fresh, resume, options, volume;
        private GameObject titleMenu, settings;
        private Text volumeCaption, screenCaption;
        private readonly List<(Button button, UnityEngine.Events.UnityAction action)> introListeners =
            new List<(Button, UnityEngine.Events.UnityAction)>();
        private bool starting;
        private const string VolumePref = "Dotorious.Settings.Volume", ScreenPref = "Dotorious.Settings.Fullscreen";
        private Vector3 followVelocity;
        public bool IntroFollow { get; set; }
        public bool IntroMoveAllowed { get; set; }
        public bool IntroDashAllowed { get; set; }
        public bool IntroInteractAllowed { get; set; }
        public bool IntroAttackAllowed { get; set; }

        partial void IntroStart()
        {
            for (int i = 0; i < SceneManager.sceneCount; ++i)
                BindOpening(SceneManager.GetSceneAt(i));
        }

        partial void IntroSceneLoaded(Scene scene) => BindOpening(scene);
        partial void IntroSceneUnloaded(Scene scene) { if (scene == openingScene) ReleaseOpening(); }
        partial void IntroDestroy() => ReleaseOpening();

        private void BindOpening(Scene scene)
        {
            var cfg = PresentationSettings;
            if (!cfg || !scene.isLoaded || scene.name != cfg.openingScene || introBody) return;
            var named = new Dictionary<string, GameObject>();
            foreach (var root in scene.GetRootGameObjects())
                foreach (var item in root.GetComponentsInChildren<Transform>(true))
                    if (!named.ContainsKey(item.name)) named.Add(item.name,item.gameObject);
            GameObject Find(string key) => named.TryGetValue(key,out var obj) ? obj : null;
            openingScene = scene;
            introBody = Find(cfg.actor)?.GetComponent<Rigidbody2D>();
            introCamera = Find(cfg.cameraName)?.GetComponent<Camera>();
            introVisual = Find(cfg.visual)?.transform;
            introBackdrop = Find(cfg.backdrop)?.transform;
            if (!introBody || !introCamera || !introVisual || !cfg.openingPlayer) {
                Debug.LogError("프롤로그 EventSO의 플레이어, 카메라, 비주얼 연결을 확인하세요.", cfg);
                return;
            }
            introAnimator = introVisual.GetComponentInChildren<Animator>(true);
            introRoute = Find("IntroPlayableRoute")?.transform;
            introMotionRenderer = introVisual.GetComponentInChildren<SpriteRenderer>(true);
            introMotion = new PlayerMotionPlayback();
            previousIntroX = introBody.position.x;
            titleMenu = Find(cfg.title);
            settings = Find(cfg.settings);
            Button Connect(string key, UnityEngine.Events.UnityAction action)
            {
                var button = Find(key)?.GetComponent<Button>();
                if (button) { button.onClick.AddListener(action); introListeners.Add((button,action)); }
                return button;
            }
            fresh = Connect(cfg.fresh, StartOpening);
            resume = Connect(cfg.resume, ResumeOpening);
            options = Connect(cfg.openSettings, OpenOpeningSettings);
            volume = Connect(cfg.volume, AdjustOpeningVolume);
            var screen = Connect(cfg.screen, ToggleOpeningScreen);
            Connect(cfg.exit, QuitOpening);
            Connect(cfg.back, CloseOpeningSettings);
            volumeCaption = volume.GetComponentInChildren<Text>(true);
            screenCaption = screen.GetComponentInChildren<Text>(true);
            resume.interactable = HasCheckpoint;
            resume.GetComponentInChildren<Text>(true).color = resume.interactable ? Color.white : new Color(.61f,.65f,.67f);
            AudioListener.volume = PlayerPrefs.GetFloat(VolumePref,.8f);
            if (!Application.isEditor && PlayerPrefs.HasKey(ScreenPref)) Screen.fullScreen = FullscreenChoice;
            EmitGameSignal("Opening.Start", introCamera.gameObject);
        }

        private void ReleaseOpening()
        {
            foreach (var link in introListeners) if (link.button) link.button.onClick.RemoveListener(link.action);
            introListeners.Clear();
            introMotion = null; introMotionRenderer = null; introRoute = null;
            introBody = null; introCamera = null; introVisual = null; introBackdrop = null; introAnimator = null;
            titleMenu = null; settings = null; starting = false;
            IntroMoveAllowed = IntroDashAllowed = IntroInteractAllowed = IntroAttackAllowed = IntroFollow = false;
            ResetOpeningMotion();
        }

        partial void IntroUpdate()
        {
            if (!introBody) return;
            var keys = Keyboard.current;
            if (keys == null) return;
            if (!starting && titleMenu && titleMenu.activeInHierarchy)
            {
                if (settings.activeSelf && (keys.escapeKey.wasPressedThisFrame || keys.xKey.wasPressedThisFrame)) CloseOpeningSettings();
                else if (keys.zKey.wasPressedThisFrame && EventSystem.current)
                {
                    var selected = EventSystem.current.currentSelectedGameObject;
                    var button = selected ? selected.GetComponent<Button>() : fresh;
                    if (button && button.isActiveAndEnabled && button.IsInteractable()) button.onClick.Invoke();
                }
            }
            if (IntroAutoStep) ReadOpeningMotion(keys);
        }

        partial void IntroFixedUpdate() { if (introBody && IntroAutoStep) SimulateIntroControls(Time.fixedDeltaTime); }
        partial void IntroLateUpdate()
        {
            if (introCamera)
            {
                var cfg = PresentationSettings;
                if (introMotion != null && introBody)
                    introMotion.Draw(introMotionRenderer, cfg.openingPlayer.Motion, introBody.position.y <= OpeningFloor(introBody.position.x) + .035f && verticalSpeed <= 0,
                        verticalSpeed, IntroMoveAllowed, rollTime > 0 ? 1 - rollTime / Mathf.Max(.01f, introRollDuration) : -1);
                if (IntroFollow && !IsCameraMovementControlled(introCamera))
                    introCamera.transform.position = Vector3.SmoothDamp(introCamera.transform.position,
                        introBody.transform.position + cfg.cameraOffset, ref followVelocity,cfg.followTime);
                else followVelocity = Vector3.zero;
                if (introBackdrop) introBackdrop.position = Vector3.right * ((introCamera.transform.position.x - cfg.openingX) * cfg.parallax);
            }
            UpdateCampaignAudio();
        }

        private void StartOpening()
        {
            if (starting) return;
            EmitGameSignal("Menu.Select", fresh.gameObject);
            starting = true;
            BeginNewGame();
            SetGlobals(PresentationSettings.newGameSignal,true);
            foreach (var button in titleMenu.GetComponentsInChildren<Button>(true)) button.interactable = false;
        }
        private void ResumeOpening()
        {
            if (starting || !HasCheckpoint) return;
            starting = true;
            EmitGameSignal("Menu.Select",resume.gameObject);
            SceneManager.LoadScene(PresentationSettings.campaignScene);
        }
        private void ShowOpeningSettings(bool visible)
        {
            EmitGameSignal("Menu.Navigate", options.gameObject);
            fresh.gameObject.SetActive(!visible);
            options.transform.parent.gameObject.SetActive(!visible);
            settings.SetActive(visible);
            if (visible) RefreshOpeningCaptions();
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject((visible ? volume : fresh).gameObject);
        }
        private void OpenOpeningSettings() => ShowOpeningSettings(true);
        private void CloseOpeningSettings() => ShowOpeningSettings(false);
        private bool FullscreenChoice => PlayerPrefs.GetInt(ScreenPref,Screen.fullScreen ? 1 : 0) == 1;
        private void AdjustOpeningVolume()
        {
            float level = AudioListener.volume >= .99f ? 0 : Mathf.Min(1, AudioListener.volume + .2f);
            AudioListener.volume = level; PlayerPrefs.SetFloat(VolumePref,level); PlayerPrefs.Save();
            EmitGameSignal("Menu.Navigate",volume.gameObject); RefreshOpeningCaptions();
        }
        private void ToggleOpeningScreen()
        {
            bool next = !FullscreenChoice;
            Screen.fullScreen = next; PlayerPrefs.SetInt(ScreenPref,next ? 1 : 0); PlayerPrefs.Save();
            EmitGameSignal("Menu.Navigate",options.gameObject); RefreshOpeningCaptions();
        }
        private void RefreshOpeningCaptions()
        {
            volumeCaption.text = "음량   " + Mathf.RoundToInt(AudioListener.volume*100) + "%";
            screenCaption.text = FullscreenChoice ? "화면   전체 화면" : "화면   창 모드";
        }
        private void QuitOpening()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
        #endregion

        #region Opening movement
        private float introHorizontal, introFacing = 1, rollFacing, rollTime, shiftTime, verticalSpeed;
        private float previousIntroX, introFootDistance;
        private bool shiftArmed, sprinting, rollRequested, jumpRequested, lastTravel, lastDash, moved, dashed, otherFoot;
        private readonly RaycastHit2D[] introHits = new RaycastHit2D[16];
        public bool IntroAutoStep { get; set; } = true;
        public int IntroDashCount { get; private set; }
        public void SetIntroHorizontal(float value) => introHorizontal = Mathf.Clamp(value,-1,1);
        public void RequestIntroDash() => rollRequested |= IntroDashAllowed;
        public void RequestIntroJump() => jumpRequested |= IntroMoveAllowed;

        private void ReadOpeningMotion(Keyboard keys)
        {
            if (Time.timeScale == 0) { shiftArmed = sprinting = false; SetIntroHorizontal(0); return; }
            var profile = PresentationSettings.openingPlayer.Data.player;
            SetIntroHorizontal((keys[profile.moveRightKey].isPressed ? 1 : 0) - (keys[profile.moveLeftKey].isPressed ? 1 : 0));
            bool bothShifts = profile.runKey == Key.LeftShift || profile.runKey == Key.RightShift;
            bool held = bothShifts ? keys.leftShiftKey.isPressed || keys.rightShiftKey.isPressed : keys[profile.runKey].isPressed;
            bool pressed = bothShifts ? keys.leftShiftKey.wasPressedThisFrame || keys.rightShiftKey.wasPressedThisFrame : keys[profile.runKey].wasPressedThisFrame;
            float threshold = PresentationSettings.openingPlayer.Combat.sprintHold;
            if (!IntroDashAllowed) shiftArmed = sprinting = false;
            else if (pressed && !shiftArmed) { shiftArmed = true; shiftTime = Time.unscaledTime; }
            if (shiftArmed && held && Time.unscaledTime-shiftTime >= threshold) sprinting = true;
            if (shiftArmed && !held) {
                if (!sprinting && Time.unscaledTime-shiftTime < threshold) RequestIntroDash();
                shiftArmed = sprinting = false;
            }
            if (keys[profile.jumpKey].wasPressedThisFrame) RequestIntroJump();
        }

        public void SimulateIntroControls(float dt)
        {
            if (!introBody || dt <= 0) return;
            var cfg = PresentationSettings;
            var data = cfg.openingPlayer.Data;
            float travelled = Mathf.Abs(introBody.position.x - previousIntroX);
            previousIntroX = introBody.position.x;
            float floor = OpeningFloor(introBody.position.x);
            bool grounded = introBody.position.y <= floor + .035f && verticalSpeed <= 0;
            if (travelled > .001f) {
                if (lastTravel && !moved) { SetGlobals(cfg.movementSignal,true); moved = true; }
                if (lastDash) { ++IntroDashCount; if (!dashed) SetGlobals(cfg.dashSignal,true); dashed = true; }
                if (IntroMoveAllowed && grounded && rollTime <= 0 && travelled < 1) {
                    introFootDistance += travelled;
                    if (introFootDistance >= cfg.openingStride) {
                        introFootDistance %= cfg.openingStride; otherFoot = !otherFoot;
                        EmitGameSignal(otherFoot ? "Foot.1.Left" : "Foot.1.Right",introBody.gameObject);
                    }
                }
            }
            if (!IntroDashAllowed) rollTime = 0;
            if (rollTime <= 0 && IntroMoveAllowed && Mathf.Abs(introHorizontal) > .001f) introFacing = Mathf.Sign(introHorizontal);
            var visualScale = introVisual.localScale;
            visualScale.x = Mathf.Abs(visualScale.x) * introFacing;
            introVisual.localScale = visualScale;
            float rollSpeed = data.player.attacks.Find(a => a != null && a.pattern == JYW.Game.ObjectMaker.ObjectPlayerAttackPattern.Dash)?.dashSpeed ?? data.core.moveSpeed*data.player.runSpeedMultiplier;
            bool rollStarted = rollRequested && IntroDashAllowed && rollTime <= 0 && IntroTravel(introFacing,rollSpeed*dt) > .001f;
            if (rollStarted) {
                var dash = data.player.attacks.Find(a => a != null && a.pattern == JYW.Game.ObjectMaker.ObjectPlayerAttackPattern.Dash);
                rollTime = dash != null ? Mathf.Max(dt,dash.activeSeconds) : .22f; rollFacing = introFacing;
                introRollDuration = rollTime;
                EmitGameSignal("Player.Roll",introBody.gameObject);
            }
            rollRequested = false;
            bool rolling = rollTime > 0;
            float face = rolling ? rollFacing : Mathf.Sign(introHorizontal);
            float speed = data.core.moveSpeed * (sprinting && IntroDashAllowed ? data.player.runSpeedMultiplier : 1);
            float distance = IntroTravel(face,rolling ? rollSpeed*Mathf.Min(rollTime,dt) : IntroMoveAllowed ? Mathf.Abs(introHorizontal)*speed*dt : 0);
            float nextFloor = OpeningFloor(introBody.position.x + face * distance);
            // Steep lips require an actual jump; continuous village slopes follow the feet.
            if (nextFloor > introBody.position.y + .23f && nextFloor > floor + .18f)
            {
                distance = 0;
                nextFloor = floor;
            }
            lastTravel = distance > .001f;
            lastDash = lastTravel && (rollStarted || (sprinting && !dashed));
            if (rolling) rollTime = lastTravel ? Mathf.Max(0,rollTime-dt) : 0;
            if (introAnimator && introAnimator.isActiveAndEnabled) {
                introAnimator.SetBool("IsGrounded",grounded && !jumpRequested);
                introAnimator.SetBool("IsRunning",rolling || sprinting);
                introAnimator.SetFloat("MoveSpeed",distance/dt);
            }
            if (rollTime > 0 && !data.player.motion?.roll) introVisual.Rotate(0,0,-rollFacing*dt*1800);
            else introVisual.localRotation = Quaternion.identity;
            if (jumpRequested && grounded && IntroMoveAllowed) {
                verticalSpeed = data.player.jumpForce; EmitGameSignal("Player.Jump",introBody.gameObject);
            }
            jumpRequested = false;
            float height = introBody.position.y;
            if (grounded && verticalSpeed <= 0) height = nextFloor;
            if (height > nextFloor+.001f || verticalSpeed > 0) {
                float gravity = cfg.gravity * data.player.gravityScale;
                verticalSpeed -= gravity * (verticalSpeed < 0f ? data.player.fallGravityMultiplier : 1f) * dt;
                height = Mathf.Max(nextFloor,height+verticalSpeed*dt);
                if (height <= nextFloor) { verticalSpeed = 0; EmitGameSignal("Player.Land",introBody.gameObject); }
            }
            if (lastTravel || !Mathf.Approximately(height,introBody.position.y))
                introBody.MovePosition(new Vector2(introBody.position.x + face*distance,height));
        }

        private float OpeningFloor(float x)
        {
            if (!introRoute || !introBody) return 0;
            var filter = new ContactFilter2D { useTriggers=false };
            int count = introBody.gameObject.scene.GetPhysicsScene2D().Raycast(new Vector2(x,5.5f),
                Vector2.down,7,filter,introFloorHits);
            for (int i=0; i<count; i++)
                if (introFloorHits[i].normal.y>.45f && introFloorHits[i].transform.IsChildOf(introRoute))
                    return introFloorHits[i].point.y;
            return 0;
        }

        private float IntroTravel(float face, float distance)
        {
            if (distance <= .001f) return 0;
            var filter = new ContactFilter2D {useTriggers=false};
            filter.SetLayerMask(PresentationSettings.openingObstacles);
            int count = introBody.Cast(Vector2.right*face,filter,introHits,distance+.01f);
            for (int i=0;i<count;i++)
                if ((!introRoute || !introHits[i].transform.IsChildOf(introRoute)) && Mathf.Abs(introHits[i].normal.x)>.3f) distance=Mathf.Min(distance,Mathf.Max(0,introHits[i].distance-.01f));
            return distance;
        }

        private void ResetOpeningMotion()
        {
            introHorizontal=rollFacing=rollTime=shiftTime=verticalSpeed=previousIntroX=introFootDistance=0;
            followVelocity=Vector3.zero; introFacing=1; IntroDashCount=0; IntroAutoStep=true;
            IntroFollow=IntroMoveAllowed=IntroInteractAllowed=IntroAttackAllowed=IntroDashAllowed=false;
            shiftArmed=sprinting=rollRequested=jumpRequested=lastTravel=lastDash=moved=dashed=otherFoot=starting=false;
        }
        #endregion
    }
}
