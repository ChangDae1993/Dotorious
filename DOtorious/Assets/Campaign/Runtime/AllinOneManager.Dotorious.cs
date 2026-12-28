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
        public PlayerActor2D.CombatMotor Fighter => (Player as PlayerActor2D)?.Combat;
        private CampaignPauseMenu pause;
        private readonly List<Coroutine> campaignRoutines=new List<Coroutine>();
        private readonly Dictionary<ObjectActor2D,Action<ObjectDamageResult>> impacts = new Dictionary<ObjectActor2D,Action<ObjectDamageResult>>();
        private readonly Dictionary<ObjectActor2D,float> nextImpact = new Dictionary<ObjectActor2D,float>();
        private bool gameInitialized,hitStopped;
        private float hitRelease;
        private Scene campaignScene;
        private Text title, condition, action, health;
        private RectTransform healthBar;
        private JourneyHud journeyHud;
        private readonly List<CampaignEncounter> upcoming = new List<CampaignEncounter>();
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
        private bool awaitingExitLanding, awaitingClueLanding;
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
        private Collider2D openingBridge;
        private SpriteRenderer travelingKeeper;
        private readonly List<Vector2> keeperFootsteps = new List<Vector2>();
        private readonly List<KeyValuePair<int, GameObject>> boardRewards = new List<KeyValuePair<int, GameObject>>();
        private SpriteRenderer background, outgoingBackground;
        private CampaignLighting campaignLight, villageLight;
        private readonly List<ObjectActor2D> enemies = new List<ObjectActor2D>();
        private AllinOneManager presentation => this;
        private bool investigated, encounterOver, didFinish;
        private string ailment => (Player as PlayerActor2D)?.Status.Effect ?? "";
        private float ailmentUntil => (Player as PlayerActor2D)?.Status.Until ?? 0;
        private ObjectActor2D bossActor;
        private HeroStrikeArt strikeArt;
        private DuelFeedback duel;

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
            BindCampaignSection(scene, scene.name);
        }
        partial void CampaignSectionEntered(string sceneName, Scene scene)
        {
            ReleaseOpening();
            BindCampaignSection(scene, sceneName);
        }
        private void BindCampaignSection(Scene scene, string sectionName)
        {
            if(!gameInitialized || !scene.isLoaded || CampaignRoot) return;
            var rules=AuthoredDocuments.OfType<CampaignGameEvent>()
                .Concat(Resources.LoadAll<CampaignGameEvent>("Campaign"))
                .FirstOrDefault(item=>item.sceneName==sectionName);
            if(!rules)return;
            CampaignRules=rules;
            campaignScene=scene;
            campaignLight = new CampaignLighting();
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
            journeyHud = new JourneyHud(health, healthBar, condition, action);
            duel = new DuelFeedback(health,condition);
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
            if (inventoryOpen) RestoreMenuClock();
            journeyHud = null;
            campaignLight?.Dispose();
            campaignLight = null;
            foreach(var handle in campaignRoutines)if(handle!=null)StopCoroutine(handle);
            campaignRoutines.Clear();
            ClearCombat();
            Satchel?.Dispose(); pause?.Dispose(); ReleaseHitStop();
            duel = null;
            Satchel=null;pause=null;cameraFeel=null;
            room=null; Player=null;ActiveStage=null; CampaignRoot=null; CampaignRules=null; worldCamera=null;
            campaignScene=default;IsBusy=false;EndingMusic=0;
        }
        private Sprite trestleWood;
        private void ClearCombat()
        {
            if (Player is PlayerActor2D fighter && fighter) fighter.PerfectDodged -= OnPerfectDodge;
            duel?.Clear();
            strikeArt = null;
            upcoming.Clear();
            if (trestleWood) Destroy(trestleWood);
            trestleWood = null;
            EndBoardTravel(false);
            FocusHook(null);
            boardLinks.Clear();
            foreach(var pair in impacts) if(pair.Key)pair.Key.Damaged-=pair.Value;
            impacts.Clear();nextImpact.Clear();
            impactFlashes.Clear();
            ReleaseHitStop();
            foreach(var enemy in enemies)if(enemy)enemy.Died-=OnEnemyDied;
            if(Player) Player.Died-=OnPlayerDied;
            Fighter?.Dispose();
            enemies.Clear();
        }
        private void CreateRoom()
        {
            IsBusy = true;
            ClearCombat();
            if (room) { room.SetActive(false); Destroy(room); }
            surrendered = null;
            ActiveStage = stages[saved.stage];
            if (ActiveStage.role == StageRole.MushroomArena && saved.route == 2) ActiveStage = paralysisStage;
            room = new GameObject(ActiveStage.number + " " + ActiveStage.place);
            room.transform.SetParent(CampaignRoot, false);
            investigated = false; encounterOver = saved.resolvedRoom == ActiveStage.number;
            bossActor = null; retreatPlaying = false; controllerReleasePending = false;
            awaitingExitLanding = awaitingClueLanding = false;
            sectionItems = null;
            terrainRoot = Instantiate(ActiveStage.terrain, room.transform);
            terrainRoot.transform.position = new Vector3(ActiveStage.width / 2, ActiveStage.terrainHeight / 2, 0);
            PlaceForestTrestles();
            openingBridge = ActiveStage.role == StageRole.Retreat && ActiveStage.bridgeCollapse &&
                !string.IsNullOrEmpty(CampaignRules.tutorialBridgeName)
                ? terrainRoot.transform.Find(CampaignRules.tutorialBridgeName)?.GetComponent<Collider2D>() : null;
            PlaceMobilityMarkers();
            background = WorldSprite("풍경", ActiveStage.backdrop, Vector2.zero, OnJourneyBoard ? -30 : -40);
            // Let the player, attack cues and interactive props carry the warmest values.
            background.color = ActiveStage.chapter switch
            {
                2 => new Color(.86f, .92f, .94f),
                3 => new Color(.93f, .88f, .92f),
                4 => new Color(.87f, .89f, .95f),
                _ => new Color(.94f, .96f, 1f)
            };
            CreateSectionItems();
            foreach (var prop in ActiveStage.decor)
            {
                if (!prop.sprite) continue;
                var item = WorldSprite(prop.sprite.name, prop.sprite, prop.position, -1);
                item.transform.localScale = Vector3.one * prop.scale;
                // Decorative scouts share silhouettes with opponents. Push them
                // into the scenery without muting the interactive clues.
                item.color = prop.sprite.name is "MossScout" or "SporeScout"
                    ? new Color(.68f, .76f, .75f) : new Color(.82f, .85f, .79f);
                campaignLight.GroundProp(item);
            }
            if (!OnJourneyBoard && !ActiveStage.IsSummit && !ActiveStage.bridgeCollapse && ActiveStage.gateSprite)
                campaignLight.GroundProp(WorldSprite("다음 지역", ActiveStage.gateSprite, ActiveStage.exit, 3));
            clueObject = null;
            CreateClue();
            Player = SpawnCharacterPrefab(CampaignRules.playerPrefab, ActiveStage.start, room.transform);
            Player.gameObject.name = "Player";
            campaignLight.Track(Player);
            if (!(Player is PlayerActor2D player))
                throw new InvalidOperationException("Campaign player prefab requires PlayerActor2D.");
            player.ActionAllowed = () => Player == player && !BlocksCombatInput;
            player.GameSignal = EmitGameSignal;
            strikeArt = player.gameObject.AddComponent<HeroStrikeArt>();
            duel.Bind(player);
            player.PerfectDodged += OnPerfectDodge;
            player.TravelBounds = new Vector2(.4f, ActiveStage.width - .4f);
            player.DeathBelow = -3f;
            player.Footsteps.Chapter = ActiveStage.chapter;
            if (PresentationSettings)
            {
                player.Footsteps.WalkStride = PresentationSettings.walkStride;
                player.Footsteps.RunStride = PresentationSettings.runStride;
            }
            if (ActiveStage.faceLeftOnEntry) Player.SetFacing(-1);
            Fighter.PrepareBindings();
            BindImpact(Player);
            if (saved.gloves) ApplyGloves();
            Player.Died += OnPlayerDied;
            PopulateEncounters();
            ConfigureBoard();
            Physics2D.SyncTransforms();
            // Arrival dialogue pauses simulation before gravity has closed the spawn
            // clearance. Only settle new actors, never a jump into an adjacent section.
            if (ActiveStage.arrival && !encounterOver && ActiveStage.role != StageRole.Retreat)
            {
                var filter = new ContactFilter2D { useTriggers = false };
                filter.SetLayerMask(LayerMask.GetMask("Ground"));
                var hits = new RaycastHit2D[8];
                SettleForArrival(player);
                foreach (var enemy in enemies) SettleForArrival(enemy);
                Physics2D.SyncTransforms();

                void SettleForArrival(ObjectActor2D actor)
                {
                    if (!actor || !actor.Body || !actor.BodyCollider || !actor.Body.simulated) return;
                    // Sweep the actual capsule so that slopes and the lips of platforms
                    // stop the actor at contact, even when its centre is over a gap.
                    int count = actor.BodyCollider.Cast(Vector2.down, filter, hits, .4f);
                    for (int i = 0; i < count; i++)
                    {
                        if (hits[i].normal.y < .65f) continue;
                        float drop = Mathf.Max(0, hits[i].distance - .005f);
                        // Interpolation cannot catch up if the very next action turns
                        // simulation off. Commit the same entry pose to both systems.
                        actor.transform.position += Vector3.down * drop;
                        actor.Body.position = actor.transform.position;
                        actor.SetLocomotionAnimation(0, true);
                        return;
                    }
                }
            }
            title.text = ActiveStage.number + "    " + ActiveStage.place;
            action.text = "";
            RefreshRoomHud(LivingEnemies());
            StoreCheckpoint();
            UpdateCamera(true);
        }
        private void PopulateEncounters()
        {
            upcoming.Clear();
            foreach (var spawn in ActiveStage.encounters)
            {
                if (encounterOver && ActiveStage.boss) continue;
                // The long galleries contain several screens of independent patrols.
                // Keep distant enemies at their authored starts until the camera approaches.
                if (OnJourneyBoard && !ActiveStage.boss && ActiveStage.routeSection.allowExitWithEnemies)
                {
                    upcoming.Add(spawn);
                    continue;
                }
                var enemy = SpawnReinforcement(spawn.prefab, spawn.position);
                if (ActiveStage.boss) bossActor = enemy;
            }
            ApproachPatrols();
        }
        private void ApproachPatrols()
        {
            if (upcoming.Count == 0 || !Player || Player.IsDead) return;
            float reach = Mathf.Max(14f, worldCamera.orthographicSize * worldCamera.aspect + 7f);
            float x = Player.transform.position.x;
            for (int i = upcoming.Count - 1; i >= 0; --i)
            {
                var point = upcoming[i];
                if (Mathf.Abs(point.position.x - x) > reach) continue;
                SpawnReinforcement(point.prefab, point.position);
                upcoming.RemoveAt(i);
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
            campaignLight.GroundProp(renderer, true);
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
            enemies.Clear();
            if (sectionItems) { sectionItems.SetActive(false); Destroy(sectionItems); }
            ActiveStage = stages[saved.stage];
            if (background && background.sprite != ActiveStage.backdrop)
            {
                if (background.sprite && ActiveStage.backdrop) StartCoroutine(BlendSectionBackdrop(ActiveStage.backdrop));
                else background.sprite = ActiveStage.backdrop;
            }
            room.name = ActiveStage.number + " " + ActiveStage.place;
            bossActor = null; surrendered = null; investigated = false; encounterOver = false;
            CreateSectionItems();
            CreateClue();
            PopulateEncounters();
            ConfigureBoard();
            Physics2D.SyncTransforms();
            title.text = ActiveStage.number + "    " + ActiveStage.place;
            condition.text = ActiveStage.boss && bossActor ? BossStatus() : ActiveStage.routeSection.objective;
            action.text = "";
            StoreCheckpoint();
        }
        private IEnumerator BlendSectionBackdrop(Sprite next)
        {
            // The two paintings have different aspect ratios. Frame each independently
            // so a zoom or a window resize during the dissolve doesn't rescale the old one.
            if (outgoingBackground) Destroy(outgoingBackground.gameObject);
            var previous = outgoingBackground = Instantiate(background, background.transform.parent, false);
            previous.sortingOrder = background.sortingOrder + 1;
            var tint = previous.color;
            background.sprite = next;
            const float duration = .36f;
            for (float t = 0; previous && t < duration; t += Time.deltaTime)
            {
                tint.a = 1 - Mathf.SmoothStep(0, 1, t / duration);
                previous.color = tint;
                yield return null;
            }
            if (previous) Destroy(previous.gameObject);
            if (outgoingBackground == previous) outgoingBackground = null;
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
            travelingKeeper = WorldSprite("동행하는 씨앗지기", CampaignRules.travelingKeeper, Player.transform.position, -1);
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
            const float trail = 1.35f;
            int first = keeperFootsteps.Count - 1;
            float distance = Vector2.Distance(foot, keeperFootsteps[first]);
            while (first > 0 && distance < trail)
            {
                distance += Vector2.Distance(keeperFootsteps[first], keeperFootsteps[first - 1]);
                first--;
            }
            if (first > 0) keeperFootsteps.RemoveRange(0, first);
            var target = keeperFootsteps[0];
            // Follow the recorded path between samples, including on a change of direction.
            if (keeperFootsteps.Count > 1 && distance > trail)
                target = Vector2.MoveTowards(target, keeperFootsteps[1], distance - trail);
            // At a stop the last step may be in mid-air or directly behind the player.
            // Rest beside them only when the ground is clear and supported on that side.
            bool resting = !BoardTraveling && Player is PlayerActor2D hero &&
                (hero.IsGrounded || IsBusy && !Player.Body.simulated) && Mathf.Abs(Player.Body.linearVelocity.x) < .1f;
            if (resting)
            {
                float side = Player.IsFacingRight ? -1.15f : 1.15f;
                if (TryKeeperFooting(foot, side, out var spot) || TryKeeperFooting(foot, -side, out spot))
                    target = spot;
            }
            float scale = travelingKeeper.transform.localScale.x;
            float breath = resting ? .018f * Mathf.Sin(Time.time * 3.5f) : 0;
            travelingKeeper.transform.localScale = new Vector3(scale, scale * (1 + breath), scale);
            target.y -= travelingKeeper.sprite.bounds.min.y * travelingKeeper.transform.localScale.y;
            Vector2 current = travelingKeeper.transform.position;
            travelingKeeper.transform.position = Vector2.MoveTowards(current, target, 18f * Time.deltaTime);
            travelingKeeper.flipX = resting ? target.x > foot.x : !Player.IsFacingRight;
        }

        private bool TryKeeperFooting(Vector2 foot, float offset, out Vector2 spot)
        {
            var mask = Player.Data.player.groundMask;
            var origin = foot + Vector2.up * .65f;
            var side = Vector2.right * offset;
            var floor = Physics2D.Raycast(origin + side, Vector2.down, 1.1f, mask);
            spot = floor.point;
            return floor.collider && floor.normal.y > .7f &&
                !Physics2D.Raycast(origin, side.normalized, Mathf.Abs(offset) + .35f, mask).collider;
        }

        // Exported rooms store the decks and soil strips in one sprite. Use their
        // actual outlines so that posts stop at the bank, even under an overhang.
        private void PlaceForestTrestles()
        {
            if (!terrainRoot.TryGetComponent<SpriteRenderer>(out var map)) return;
            var terrain = map.sprite;
            var shape = terrainRoot.GetComponent<PolygonCollider2D>();
            if (!shape || !terrain || terrain.packed) return;
            var corners = new List<Vector2>(4);
            var ground = new List<Rect>();
            var decks = new List<Rect>();
            for (int i = 0; i < shape.pathCount; i++)
            {
                if (shape.GetPath(i, corners) != 4) continue;
                Vector2 min = Vector2.Min(corners[0], corners[2]);
                Vector2 max = Vector2.Max(corners[0], corners[2]);
                var strip = new Rect(min, max - min);
                if (strip.width >= 3f && Mathf.Abs(strip.height - 1f / 3f) < .01f) decks.Add(strip);
                else ground.Add(strip);
            }
            foreach (var deck in decks)
            {
                if (!trestleWood)
                {
                    Vector2 uv = (deck.min + new Vector2(.1f, .025f)) * terrain.pixelsPerUnit + terrain.pivot;
                    Rect cut = new Rect(uv, new Vector2(3f, .28f) * terrain.pixelsPerUnit);
                    trestleWood = Sprite.Create(terrain.texture, cut, new Vector2(0, .5f), terrain.pixelsPerUnit,
                        0, SpriteMeshType.FullRect);
                }
                Prop(deck, 1);
                Prop(deck, -1);
            }

            void Prop(Rect deck, int inward)
            {
                float edge = inward > 0 ? deck.xMin : deck.xMax;
                // Find a full post-width of support. The first solid strip below
                // the foot hides the cut end of the timber, including on slopes.
                for (float inset = .54f; inset < deck.width * .5f; inset += .1f)
                {
                    float x = edge + inward * inset;
                    float floor = float.NegativeInfinity;
                    foreach (var bank in ground)
                        if (x - .20f >= bank.xMin && x + .20f <= bank.xMax && bank.yMax < deck.yMin)
                            floor = Mathf.Max(floor, bank.yMax);
                    if (float.IsNegativeInfinity(floor)) continue;
                    var top = new Vector2(x, deck.yMin + .08f);
                    var foot = new Vector2(x, floor - .08f);
                    float reach = Mathf.Min(.92f, (top.y - foot.y) * .55f, deck.width * .5f - inset + .25f);
                    Beam(top, foot, .30f, -2);
                    Beam(top + Vector2.right * (inward * reach), top + Vector2.down * reach, .19f, -3);
                    return;
                }
            }

            void Beam(Vector2 start, Vector2 end, float width, int order)
            {
                Vector2 at = map.transform.TransformPoint(start);
                Vector2 axis = (Vector2)map.transform.TransformPoint(end) - at;
                var beam = WorldSprite("통나무 받침", trestleWood, at, order);
                beam.transform.rotation = Quaternion.Euler(0, 0, Mathf.Atan2(axis.y, axis.x) * Mathf.Rad2Deg);
                beam.transform.localScale = new Vector3(axis.magnitude / trestleWood.bounds.size.x,
                    width / trestleWood.bounds.size.y, 1);
                beam.color = order == -2 ? new Color(.66f, .71f, .68f) : new Color(.52f, .57f, .55f);
            }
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
                var controls = Player.GetComponent<PlayerActor2D>();
                // Travel owns both input release and physics until the hook or burrow finishes.
                if (controls.Mobility.IsTraveling)
                    controls.Mobility.SetTravelPaused(pause);
                else
                {
                    // A menu freezes the current jump. Save its velocity before disabling input cancels movement.
                    var momentum = pause && inventoryOpen && !controls.IsGrounded && !controls.Combat.IsDodging
                        ? Player.Body.linearVelocity : Vector2.zero;
                    controls.ControlsEnabled = false;
                    controllerReleasePending = !pause;
                    if (!pause) consumedInputFrame = Time.frameCount;
                    if (pause)
                    {
                        Player.Body.linearVelocity = momentum;
                        if (controls.IsGrounded) Player.SetLocomotionAnimation(0f, true);
                    }
                    Player.Body.simulated = !pause;
                }
            }
            foreach (var actor in enemies)
            {
                if (!actor || actor.IsDead) continue;
                actor.GetComponent<EnemyActor2D>().BrainEnabled = !pause;
                if (pause) actor.Body.linearVelocity = Vector2.zero;
                actor.Body.simulated = !pause;
            }
        }
        public bool CanShop => !IsBusy && !didFinish && ActiveStage && !ActiveStage.boss && LivingEnemies() == 0;
        public void SetInventoryOpen(bool open)
        {
            if (open && (IsBusy || didFinish)) return;
            if (open == inventoryOpen) return;
            if (open)
            {
                // Keep cooldowns, projectile lifetimes and status timers in step with the paused actors.
                ReleaseHitStop();
                menuTimeScale = Time.timeScale;
                Time.timeScale = 0;
                inventoryOpen = true;
                if (action) action.enabled = false;
            }
            else RestoreMenuClock();
            IsBusy = open;
            StopActors(open);
        }
        private bool inventoryOpen;
        private float menuTimeScale;

        private void RestoreMenuClock()
        {
            if (Time.timeScale == 0) Time.timeScale = menuTimeScale;
            if (action) action.enabled = true;
            inventoryOpen = false;
        }

        private int LivingEnemies()
        {
            int total = upcoming.Count;
            foreach (var enemy in enemies) if (enemy && !enemy.IsDead) total++;
            return total;
        }
        private void RefreshHealthHud(ObjectActor2D actor)
        {
            journeyHud?.Health(actor);
        }

        private void RefreshRoomHud(int active)
        {
            RefreshHealthHud(Player);
            string text = null;
            if (OnJourneyBoard && (!ActiveStage.boss || encounterOver))
            {
                var section = ActiveStage.routeSection;
                string objective = investigated && !string.IsNullOrEmpty(section.afterClueObjective)
                    ? section.afterClueObjective : section.objective;
                if (!string.IsNullOrEmpty(objective)) text = objective;
            }
            if (text == null)
                text = ActiveStage.boss && active > 0 ? BossStatus() :
                    active > 0 ? "남은 적   " + active : !investigated && clueObject && !ActiveStage.optionalClue ? ActiveStage.clueName : "길이 열렸다";
            if (Time.time < ailmentUntil) text += "    ·    " + ailment;
            condition.text = text;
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
                Player.GetComponent<PlayerActor2D>().ControlsEnabled = ailment != "마비";
            }
            if (!IsBusy) ApproachPatrols();
            var active = LivingEnemies();
            RefreshRoomHud(active);
            if (IsBusy || Player.IsDead) return;
            if (BoardTraveling)
            {
                if (((PlayerActor2D)Player).Mobility.TryReleaseInput())
                {
                    FocusHook(null);
                    action.text = "";
                }
                return;
            }
            Vector2 pos = Player.transform.position;
            var route = ActiveStage.routeSection;
            bool nearClue = clueObject && !investigated && Vector2.Distance(pos, ActiveStage.clue) < (OnJourneyBoard ? route.clueRadius : 2.6f);
            if ((ActiveStage.number is "4-3" or "5-3") && !investigated && clueObject && Player is PlayerActor2D jumper)
            {
                bool aboveClue = pos.y >= ActiveStage.clue.y && Mathf.Abs(pos.x - ActiveStage.clue.x) < 2.6f;
                nearClue = nearClue || aboveClue || awaitingClueLanding;
                // Walking back away from the clue during a jump cancels that pending landing.
                nearClue &= Mathf.Abs(pos.x - ActiveStage.clue.x) < 4f && pos.y > ActiveStage.clue.y - 2f;
                awaitingClueLanding = nearClue && (!jumper.IsGrounded || Mathf.Abs(jumper.Body.linearVelocity.y) > .1f);
                nearClue = nearClue && !awaitingClueLanding;
            }
            bool nearExit = Vector2.Distance(pos, ActiveStage.exit) < (OnJourneyBoard ? route.exitRadius : 2.5f);
            bool pressToInvestigate = ActiveStage.optionalClue || OnJourneyBoard && route.interactToInvestigate;
            bool clueReady = !OnJourneyBoard || !route.clearEnemiesBeforeClue || active == 0;
            action.text = nearClue && pressToInvestigate && clueReady ? "Z / X   " + ActiveStage.clueName : "";
            // Show the low-passage prompt on the approach, without covering an interaction.
            if ((OnJourneyBoard || !investigated && !nearClue) && string.IsNullOrEmpty(action.text) &&
                route != null && route.hintRadius > 0 &&
                Vector2.Distance(pos, route.hintPosition) <= route.hintRadius)
                action.text = route.passageHint;
            if (!OnJourneyBoard && investigated && Time.time >= ailmentUntil && route != null && route.hintRadius > 0 &&
                !string.IsNullOrEmpty(route.passageHint) && Vector2.Distance(pos, route.hintPosition) <= route.hintRadius)
                condition.text = active > 0 ? "적 " + active + "  ·  " + route.passageHint : route.passageHint;
            if (OnJourneyBoard && TryBoardReward(pos)) return;
            if (OnJourneyBoard && TryBoardMobilityInput()) return;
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
                condition.text = "벌목기가 건넌 나무다리로";
                action.text = openingBridge
                    ? pos.x > openingBridge.bounds.center.x ? "← 왼쪽 나무다리로" : "오른쪽 나무다리로 →"
                    : "기계를 따라 다리로";
                var controls = Player.GetComponent<PlayerActor2D>();
                // Enter from the whole authored bridge deck, only when it supports the player.
                // A nearby wall, a jump above it, or the corridor below must not collapse it.
                bool onBridge = openingBridge ? controls.GroundHit.collider == openingBridge : nearExit;
                if (controls.IsGrounded && onBridge)
                {
                    RunCampaignSequence(DropFromOpeningBridge());
                    return;
                }
            }
            // A running jump can carry the hero beyond the right edge of the trigger.
            bool crossedExit = awaitingExitLanding && pos.x >= ActiveStage.exit.x;
            awaitingExitLanding = false;
            if (nearExit || crossedExit)
            {
                if (active > 0 && !(OnJourneyBoard && route.allowExitWithEnemies))
                {
                    if (!IsBossFight) action.text = "남은 적을 물리치면 길이 열립니다";
                }
                else if (!investigated && clueObject && !ActiveStage.optionalClue) action.text = ActiveStage.clueName + " 조사";
                else if (retreatPlaying) action.text = "벌목기가 숲으로 달아나고 있다";
                else if ((!ActiveStage.boss || encounterOver) && !(ActiveStage.role == StageRole.Retreat && ActiveStage.bridgeCollapse))
                {
                    // The ground probe can still report contact on the first tick out of a burrow.
                    if (OnJourneyBoard && saved.stage + 1 < stages.Length && stages[saved.stage + 1].arrival &&
                        Player is PlayerActor2D hero && (!hero.IsGrounded || hero.Body.linearVelocity.y > .1f))
                    {
                        awaitingExitLanding = true;
                        return;
                    }
                    RunCampaignSequence(Advance());
                    return;
                }
            }
        }

        private string BossStatus()
        {
            if (IsBossFight)
                return bossActor.Data.displayName + "    " + bossActor.CurrentHealth + " / " + bossActor.MaxHealth;
            foreach (var enemy in enemies)
                if (enemy && !enemy.IsDead) return enemy.Data.displayName + "    " + enemy.CurrentHealth + " / " + enemy.MaxHealth;
            return "";
        }
        private IEnumerator Investigate()
        {
            IsBusy = true; investigated = true;
            if (!ActiveStage.IsSummit) EmitGameSignal("Clue.Found",Player.gameObject);
            else condition.transform.parent.gameObject.SetActive(false);
            if (ActiveStage.awardsGloves && !saved.gloves) { saved.gloves = true; ApplyGloves(); StoreCheckpoint(); }
            if (clueObject && !ActiveStage.keepClueVisible) clueObject.SetActive(false);
            // An automatic clue can pause a jump over a gap. Resume its existing arc.
            var hero = Player as PlayerActor2D;
            bool rising = !OnJourneyBoard && !ActiveStage.optionalClue && ActiveStage.investigation &&
                hero && !hero.IsGrounded && hero.Body.linearVelocity.y > 0;
            Vector2 momentum = rising ? hero.Body.linearVelocity : Vector2.zero;
            yield return Play(ActiveStage.investigation);
            if (rising && hero && hero == Player && !hero.IsDead && hero.Body.simulated)
                hero.Body.linearVelocity = momentum;
            if (OnJourneyBoard && ActiveStage.routeSection.keeperJoinsAfterClue) JoinSeedKeeper();
            if (OnJourneyBoard && ActiveStage.routeSection.openLeverAfterClue && leverBarrier)
                leverBarrier.SetActive(false);
            IsBusy = false;
        }
        private void ApplyGloves()
        {
            ((PlayerActor2D)Player).ScaleAttackRecovery(CampaignRules.gloveCooldownMultiplier);
        }

        public bool IsBossActor(ObjectActor2D actor) => actor && actor == bossActor;
        private ObjectActor2D SpawnCharacterPrefab(GameObject prefab, Vector2 point, Transform parent)
        {
            if (!prefab || !prefab.TryGetComponent<ObjectActor2D>(out var template))
                throw new InvalidOperationException("A PlayerActor2D or EnemyActor2D prefab is required.");
            var actor = Instantiate(template, point, template.transform.rotation, parent);
            Actors.Bind(actor);
            return actor;
        }
        public ObjectActor2D SpawnReinforcement(EnemySO definition, Vector2 point) =>
            SpawnReinforcement(definition ? definition.GeneratedPrefab : null, point);
        public ObjectActor2D SpawnReinforcement(GameObject prefab, Vector2 point)
        {
            var enemy = SpawnCharacterPrefab(prefab,point,sectionItems ? sectionItems.transform : room.transform);
            if (!(enemy is EnemyActor2D opponent))
                throw new InvalidOperationException("Campaign enemy prefab requires EnemyActor2D.");
            opponent.GameSignal = EmitGameSignal;
            float inset = Mathf.Max(.4f, opponent.BodyCollider.bounds.extents.x + Physics2D.defaultContactOffset);
            opponent.TravelBounds = new Vector2(inset, ActiveStage.width - inset);
            opponent.DeathBelow = -3f;
            opponent.ConfigureSpecial(() => Player, () => !IsBusy && opponent.BrainEnabled,
                () => new Vector2(1, ActiveStage.width-1), SpawnReinforcement, EmitGameSignal);
            opponent.EnableCampaignCombat();
            BindImpact(enemy);
            campaignLight.Track(enemy);
            enemy.Died += OnEnemyDied;
            // The machine is on the left bank facing the player in the preceding shot.
            enemy.SetFacing(ActiveStage.role == StageRole.Retreat && Player ? Player.Body.position.x - point.x : -1f);
            enemies.Add(enemy);
            return enemy;
        }
        private void OnEnemyDied(ObjectActor2D actor)
        {
            if (impacts.TryGetValue(actor, out var callback)) actor.Damaged -= callback;
            impacts.Remove(actor);
            nextImpact.Remove(actor);
            if (actor == bossActor && ActiveStage.role == StageRole.Retreat)
            {
                var fleeing = WorldSprite("FleeingMachine", actor.SpriteRenderer.sprite, actor.SpriteRenderer.transform.position, 7);
                float destinationX = openingBridge ? openingBridge.bounds.center.x : ActiveStage.exit.x;
                fleeing.flipX = (destinationX >= fleeing.transform.position.x) != actor.Data.facesRightByDefault;
                fleeing.transform.localScale = actor.SpriteRenderer.transform.lossyScale;
            }
            else if (actor == bossActor)
            {
                // The verdict must not resume a delayed binding hit after the boss has fallen.
                if (Player is PlayerActor2D hero && hero.Status.Effect == "속박")
                    hero.Status.Clear();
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
            var controls = Player.GetComponent<PlayerActor2D>();
            controls.ControlsEnabled = false;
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
            // The dead actor can disappear before the next HUD update.
            RefreshHealthHud(actor);
            EmitGameSignal("Player.Defeat",actor.gameObject);
            IsBusy = true; saved.deaths++; StoreCheckpoint(); RunCampaignSequence(Retry());
        }
        private IEnumerator Retry()
        {
            action.text = "쓰러졌다  ·  마지막 장소로 돌아갑니다";
            yield return new WaitForSecondsRealtime(1.1f);
            CreateRoom();
            if (ActiveStage.skipArrivalOnRetry) IsBusy = false;
            else yield return Arrival();
        }

        partial void CampaignUpdate()
        {
            if (!CampaignRoot)return;
            if(hitStopped && (Time.unscaledTime>=hitRelease || IsBusy))ReleaseHitStop();
            foreach (var flash in impactFlashes) flash.Tick();
            CampaignGameplayInput();
            bool wasOpen = inventoryOpen;
            Satchel?.Tick();
            if (!wasOpen || inventoryOpen) pause?.Tick();
        }
        partial void CampaignFixedUpdate() { }
        partial void CampaignAfterActorsUpdate() { }
        // The machine's first lines are played over live input. Leave the fighting plane
        // and both meters clear, then return the pooled speech view to the cinematic layout.
        private bool LiveOpening => ActiveStage && ActiveStage.role == StageRole.Retreat &&
                                    !IsBusy && !encounterOver && !retreatPlaying;
        partial void CampaignSpeechLayout(PortraitSpeechCanvas canvas, ref Action restore)
        {
            if (!LiveOpening) return;
            var panel = canvas.transform.Find("DialoguePanel") as RectTransform;
            if (!panel) return;
            var icon = panel.Find("Portrait") as RectTransform;
            var speaker = panel.Find("SpeakerName") as RectTransform;
            var line = panel.Find("DialogueText") as RectTransform;
            if (!icon || !speaker || !line) return;
            static Action Position(RectTransform item, float x, float y, float width, float height)
            {
                var min = item.anchorMin;
                var max = item.anchorMax;
                var position = item.anchoredPosition;
                var size = item.sizeDelta;
                item.anchorMin = item.anchorMax = new Vector2(.5f, 1);
                item.anchoredPosition = new Vector2(x,y);
                item.sizeDelta = new Vector2(width,height);
                return () =>
                {
                    if (!item) return;
                    item.anchorMin = min;
                    item.anchorMax = max;
                    item.anchoredPosition = position;
                    item.sizeDelta = size;
                };
            }
            float top = ((RectTransform)panel.parent).rect.width < 1770 ? -284 : -99;
            restore = Position(panel, 0, top, 724, 132);
            restore += Position(icon, -295, -66, 112, 112);
            restore += Position(speaker, 58, -34, 566, 48);
            restore += Position(line, 58, -93, 566, 66);
        }
        partial void CampaignLateUpdate()
        {
            if(!CampaignRoot || !Player)return;
            bool inDialogue = IsBusy || (IsEventRunning && !LiveOpening);
            duel?.Tick(bossActor as EnemyActor2D, inDialogue, ActiveStage, action);
            journeyHud?.Tick(Player as PlayerActor2D, bossActor, inDialogue);
            TickTravelingKeeper();
            campaignLight?.Tick();
            UpdateCamera(false);
        }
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
            // The low central path in 3-5 sits behind the item strip on very wide screens.
            Satchel?.view.PlaceQuickBar((ActiveStage.number is "3-2" or "3-5" or "4-5") && worldCamera.aspect >= 3f);
            FrameLandscape(background);
            if (outgoingBackground) FrameLandscape(outgoingBackground);
        }

        private void FrameLandscape(SpriteRenderer layer)
        {
            if (!layer || !layer.sprite) return;
            float half = worldCamera.orthographicSize;
            float horizontal = half * worldCamera.aspect;
            var view = worldCamera.transform;
            var bounds = layer.sprite.bounds;
            float scale = Mathf.Max(2 * horizontal / bounds.size.x, 2 * half / bounds.size.y) * 1.11f;
            // Keep the full parallax excursion inside the image, even at 32:9.
            float x = Mathf.Clamp(2 * view.position.x / ActiveStage.width - 1, -1, 1);
            float y = Mathf.Clamp(2 * view.position.y / ActiveStage.terrainHeight - 1, -1, 1);
            var offset = new Vector3(-x * horizontal * .095f, -y * half * .075f, 0);
            layer.transform.SetPositionAndRotation(view.position + Vector3.forward * 15 +
                view.rotation * (offset - bounds.center * scale), view.rotation);
            layer.transform.localScale = Vector3.one * scale;
        }
        public void ReturnToTitle() { Time.timeScale = 1; SceneManager.LoadScene(CampaignRules.endingScene); }
        #endregion

        #region Combat and movement
        private readonly List<PlayerActor2D.MobilityTarget> boardLinks = new List<PlayerActor2D.MobilityTarget>();
        private LineRenderer focusedTether, focusedRing;
        private Color ringStart, ringEnd;
        private float ringWidth;
        private bool BoardTraveling => Player is PlayerActor2D actor && actor.Mobility.IsTraveling;
        private void EndBoardTravel(bool reached) => (Player as PlayerActor2D)?.Mobility.EndBoardTravel(reached);

        private void PlaceMobilityMarkers()
        {
            if (!OnJourneyBoard || CampaignRules.mobilityPoints == null) return;
            foreach (var point in CampaignRules.mobilityPoints)
            {
                if (point == null) continue;
                var prefab = point.kind == CampaignMobilityKind.Burrow ? CampaignRules.burrowMarker : CampaignRules.grappleMarker;
                if (!prefab) continue;
                var marker = Instantiate(prefab, point.position + point.markerOffset, Quaternion.identity, room.transform);
                // Cache the authored points once per board, including across adjacent sections.
                boardLinks.Add(new PlayerActor2D.MobilityTarget
                {
                    point = new PlayerActor2D.MobilityPoint
                    {
                        kind = (PlayerActor2D.MobilityKind)point.kind,
                        position = point.position, destination = point.destination, approach = point.approach,
                        tuckWidth = point.tuckWidth, releaseInAir = point.releaseInAir, chainOnHold = point.chainOnHold
                    },
                    tether = marker.transform.Find("Tether")?.GetComponent<LineRenderer>()
                });
            }
        }

        private void FocusHook(LineRenderer tether)
        {
            if (focusedTether != tether)
            {
                if (focusedRing)
                {
                    focusedRing.startColor = ringStart;
                    focusedRing.endColor = ringEnd;
                    focusedRing.widthMultiplier = ringWidth;
                }
                focusedTether = tether;
                focusedRing = tether ? tether.transform.parent.Find("Ring")?.GetComponent<LineRenderer>() : null;
                if (!focusedRing) return;
                ringStart = focusedRing.startColor;
                ringEnd = focusedRing.endColor;
                ringWidth = focusedRing.widthMultiplier;
            }
            if (!focusedRing || !tether) return;
            // The cream edge follows the selected bud even when two anchors are in reach.
            float pulse = .5f + .5f * Mathf.Sin(Time.time * 6);
            focusedRing.startColor = focusedRing.endColor =
                Color.Lerp(new Color(1f, .79f, .50f), new Color(1f, .96f, .77f), tether.enabled ? 1f : pulse);
            focusedRing.widthMultiplier = ringWidth * (tether.enabled ? 1.85f : 1.3f + .25f * pulse);
        }

        private bool TryBoardMobilityInput()
        {
            var controller = (PlayerActor2D)Player;
            var result = controller.TryMobilityInput(boardLinks, CanUseBoardBurst, CanUseBoardHook, out var selected);
            bool hook = selected?.point.kind == PlayerActor2D.MobilityKind.Grapple;
            FocusHook(hook ? selected.tether : null);
            if (controller.Mobility.HookObstructed && string.IsNullOrEmpty(action.text))
                action.text = "덩굴까지 길이 막혔다  ·  옆으로 이동해 다시 시도";
            if (result == PlayerActor2D.MobilityInputResult.None) return false;
            var settings = controller.Data.player;
            if (result == PlayerActor2D.MobilityInputResult.Started && hook)
            {
                action.text = settings.boardAbilityKey + "   놓기";
                if (settings.jumpKey != Key.None && settings.jumpKey != settings.boardAbilityKey)
                    action.text += "     " + settings.jumpKey + "   뛰어내리기";
                return true;
            }
            if (string.IsNullOrEmpty(action.text))
            {
                string hint = selected.point.kind == PlayerActor2D.MobilityKind.Burrow ? "   땅굴 돌진" :
                    selected.point.chainOnHold ? " 길게   연속 후킹" :
                    controller.Mobility.CanChainUp ? "   위쪽 덩굴 잡기" : "   덩굴 후킹  ·  다시 눌러 놓기";
                action.text = settings.boardAbilityKey + hint;
            }
            if (result == PlayerActor2D.MobilityInputResult.Available) return false;
            if (result == PlayerActor2D.MobilityInputResult.Blocked)
            {
                consumedInputFrame = Time.frameCount;
                controller.ControlsEnabled = false;
                controllerReleasePending = true;
                action.text = "출구가 막혀 있다";
            }
            return true;
        }

        private void BindImpact(ObjectActor2D target)
        {
            Action<ObjectDamageResult> handler = hit=>HandleImpact(target,hit);
            impacts.Add(target,handler); target.Damaged+=handler;
        }
        private void HandleImpact(ObjectActor2D target,ObjectDamageResult hit)
        {
            if (target == Player && !hit.IsDead) RefreshHealthHud(target);
            var request=hit.Request;
            if(IsBusy || hit.AppliedDamage<=0 || !request.Source || (request.Cause!=ObjectDamageCause.Attack && request.Cause!=ObjectDamageCause.Contact))return;
            var attacker=request.Source.GetComponentInParent<ObjectActor2D>();
            // A projectile can land after the shooter has died or started a different move.
            if(attacker!=Player && target!=Player)return;
            duel?.Hit(target, hit);
            if (target != Player && strikeArt) strikeArt.Confirm(target, hit);
            string kind = target == Player ? "Hurt" :
                hit.IsDead || request.Impact == ObjectImpactKind.Finisher ? "Finisher" :
                request.Impact == ObjectImpactKind.Heavy ? "Heavy" : "Light";
            float now=Time.unscaledTime;
            if(kind!="Finisher" && nextImpact.TryGetValue(target,out var until) && now<until)return;
            const string prefix="Campaign.Impact.";
            nextImpact[target]=now+Mathf.Max(0,GetGlobal<float>(prefix+"Interval"));
            string cue = "Impact." + kind;
            if (!hit.IsDead) EmitGameSignal(cue,target.gameObject);
            // The death cue already emits debris and audio. Add only the contact frame.
            ShowImpactFlash(cue, target, hit);
            cameraFeel?.OnConfirmed(target,hit);
            float duration=GetGlobal<float>(prefix+kind+"Stop");
            if (request.Move == ObjectCombatMove.Counter) duration = Mathf.Max(duration, .092f);
            else if (request.Move == ObjectCombatMove.Plunge) duration = Mathf.Max(duration, .06f);
            ApplyImpactPause(duration,now);
        }
        private void OnPerfectDodge()
        {
            if (IsBusy || !Player || Player.IsDead) return;
            duel?.PerfectDodge();
            cameraFeel?.Evade();
            ApplyImpactPause(.082f,Time.unscaledTime);
        }
        private void ApplyImpactPause(float duration,float now)
        {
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

        // A bright contact frame precedes the moving fragments, even while the particle
        // simulation is slowed by hit-stop. Reuse the same authored sprite and renderer.
        private readonly List<ImpactFlash> impactFlashes = new List<ImpactFlash>();
        private void ShowImpactFlash(string cue, ObjectActor2D target, ObjectDamageResult hit)
        {
            if (!room || !GameplayBindings || GameplayBindings.Reactions == null) return;
            foreach (var binding in GameplayBindings.Reactions)
            {
                if (binding == null || binding.Signal != cue || !binding.Cue) continue;
                var steps = binding.Cue.ConditionSteps;
                var particles = steps != null && steps.Length > 0 ? steps[0]?.Components?.ParticleEvent?.Prefab : null;
                if (!particles) return;
                var sheet = particles.textureSheetAnimation;
                var art = sheet.enabled && sheet.spriteCount > 0 ? sheet.GetSprite(0) : null;
                if (!art) return;
                var flash = impactFlashes.Find(item => !item.Active);
                if (flash == null)
                {
                    flash = new ImpactFlash(room.transform);
                    impactFlashes.Add(flash);
                }
                flash.Start(art, target, hit);
                return;
            }
        }

        private sealed class ImpactFlash
        {
            private readonly SpriteRenderer ink;
            private bool guarded;
            private Vector2 at, drift;
            private float started, duration, angle;
            public bool Active => ink.enabled;
            public ImpactFlash(Transform parent)
            {
                var go = new GameObject("Impact");
                go.transform.SetParent(parent, false);
                ink = go.AddComponent<SpriteRenderer>();
                ink.sortingOrder = 59;
            }
            public void Start(Sprite art, ObjectActor2D target, ObjectDamageResult hit)
            {
                float dx = target.transform.position.x - hit.Request.SourcePosition.x;
                float direction = Mathf.Abs(dx) > .001f ? Mathf.Sign(dx) : target.IsFacingRight ? -1f : 1f;
                bool finish = hit.IsDead || hit.Request.Impact == ObjectImpactKind.Finisher;
                bool heavy = hit.Request.Impact == ObjectImpactKind.Heavy;
                guarded = hit.Guarded;
                duration = finish ? .175f : heavy ? .14f : .10f;
                angle = direction * (finish ? 16f : heavy ? -24f : 6f);
                at = hit.ContactPoint;
                if (hit.Request.Move == ObjectCombatMove.Counter) at += new Vector2(.3f * direction, -.12f);
                if (hit.Request.Move == ObjectCombatMove.Plunge) at.y -= .28f;
                drift = hit.Request.Move switch
                {
                    ObjectCombatMove.Launcher => new Vector2(.08f * direction, .49f),
                    ObjectCombatMove.Plunge => new Vector2(.12f * direction, -.28f),
                    ObjectCombatMove.Counter => new Vector2(.40f * direction, .12f),
                    _ => new Vector2(direction * .18f, finish ? .24f : .06f)
                };
                if (hit.Request.Move == ObjectCombatMove.Launcher) angle = direction * 60f;
                started = Time.unscaledTime;
                ink.sprite = art;
                ink.flipX = direction < 0;
                ink.enabled = true;
                Tick();
            }
            public void Tick()
            {
                if (!Active) return;
                float t = (Time.unscaledTime - started) / duration;
                if (t >= 1f) { ink.enabled = false; return; }
                float scale = t < .2f ? Mathf.Lerp(.8f, 1.15f, t * 5f) : 1.15f + .18f * (t - .2f);
                ink.transform.SetPositionAndRotation(at + drift * t, Quaternion.Euler(0, 0, angle * (1 - t)));
                scale *= guarded ? .44f : .62f;
                ink.transform.localScale = new Vector3(scale, scale * (1 - t * t), 1);
                var color = guarded ? new Color(.48f, .78f, 1) : Color.white;
                color.a = 1 - Mathf.SmoothStep(0, 1, t);
                ink.color = color;
            }
        }

        // All five clips target the artwork's SpriteRenderer. Physics, facing and action timing
        // stay with the actor. The ordinary Animator retains ownership of attacks and ground travel.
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
            private PlayerActor2D controller;
            private PlayerActor2D.CombatMotor fighter;
            private Vector2 center, smoothVelocity;
            private float followHeight;
            private float baseSize, lead, lean, zoom, impactAge, amplitude, lastAspect;
            private float openingCameraRight;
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
                openingCameraRight = Mathf.Max(0, setting("Campaign.Camera.OpeningRightBoundary", openingCameraRight));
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

            private float focusTime;
            internal void Evade() => focusTime = .31f;

            internal void OnConfirmed(ObjectActor2D target,ObjectDamageResult hit)
            {
                if (!run || run.IsBusy || !hero || !target || !target.transform.IsChildOf(run.CampaignRoot)
                    || hit.AppliedDamage <= 0 || !hit.Request.Source) return;
                var attacker = hit.Request.Source.GetComponentInParent<ObjectActor2D>();
                if (target != hero && attacker != hero) return;
                float horizontal = target.transform.position.x - hit.Request.SourcePosition.x;
                if (Mathf.Abs(horizontal) < .01f) horizontal = hero.IsFacingRight ? 1 : -1;
                bool finisher = hit.IsDead || hit.Request.Impact == ObjectImpactKind.Finisher;
                bool heavy = hit.Request.Impact == ObjectImpactKind.Heavy;
                hitDirection = new Vector2(Mathf.Sign(horizontal), finisher ? .65f : heavy ? -.4f : .25f);
                switch (hit.Request.Move)
                {
                    case ObjectCombatMove.Launcher: hitDirection = new Vector2(Mathf.Sign(horizontal)*.35f, 1f); break;
                    case ObjectCombatMove.Plunge: hitDirection = new Vector2(Mathf.Sign(horizontal)*.24f, -1f); break;
                    case ObjectCombatMove.Counter: focusTime = .23f; break;
                }
                float scale = target == hero ? 1.1f : finisher ? 1.35f : heavy ? 1.02f : .68f + .04f * Mathf.Min(6,hit.AppliedDamage);
                amplitude = Mathf.Max(ImpactWeight,hitStrength*scale);
                impactAge = 0;
                activeHit = true;
            }

            public void Track(Camera view, ObjectActor2D player, CampaignStage stage, bool busy, bool snap)
            {
                if (!snap && hero == player && run.inventoryOpen) return;
                if (hero != player || snap)
                {
                    hero = player;
                    controller = hero.GetComponent<PlayerActor2D>();
                    fighter = run.Fighter;
                    if (baseSize <= 0) baseSize = view.orthographicSize;
                    smoothVelocity = Vector2.zero;
                    followHeight = hero.transform.position.y;
                    focusTime = 0f;
                    lead = lean = zoom = amplitude = 0;
                    activeHit = false;
                    if (speedLines) speedLines.alpha = 0;
                    snap = true;
                }
                float dt = Mathf.Min(Time.captureDeltaTime > 0 ? Time.captureDeltaTime : Time.unscaledDeltaTime,.05f);
                float vx = hero.Body.linearVelocity.x;
                bool hooked = controller.Mobility.IsGrappling;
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
                view.transform.rotation = Quaternion.Euler(0,0,lean);
                float angle = Mathf.Abs(lean)*Mathf.Deg2Rad;
                focusTime = Mathf.Max(0f, focusTime - dt);
                float halfY = baseSize + zoom - .22f * Mathf.SmoothStep(0f,1f,focusTime/.31f);
                float lift = 1.48f;
                // Keep the rotated viewport inside the short rooms on ultrawide displays.
                if (stage.chapter >= 2)
                {
                    float limit = stage.width * .5f / (view.aspect * Mathf.Cos(angle) + Mathf.Sin(angle));
                    if (halfY > limit)
                    {
                        // A resized view must not ease from an out-of-frame vertical center.
                        if (!Mathf.Approximately(lastAspect, view.aspect))
                        {
                            snap = true;
                            smoothVelocity = Vector2.zero;
                        }
                        lift *= limit / halfY;
                        halfY = limit;
                    }
                }
                lastAspect = view.aspect;
                view.orthographicSize = halfY;
                float halfX = halfY * view.aspect;
                float marginX = halfX*Mathf.Cos(angle)+halfY*Mathf.Sin(angle);
                float marginY = halfX*Mathf.Sin(angle)+halfY*Mathf.Cos(angle);
                Vector2 pos = hero.transform.position;
                float viewWidth = stage.role == StageRole.Retreat && openingCameraRight > 0
                    ? Mathf.Min(openingCameraRight, stage.width) : stage.width;
                // A normal hop should keep the takeoff ledge readable. Follow the hook immediately,
                // and reveal more ground before reaching the bottom of a shaft.
                if (snap || controller.IsGrounded || hooked) followHeight = pos.y;
                else followHeight = Mathf.Clamp(followHeight, pos.y - halfY * .22f, pos.y + .12f);
                float fall = Mathf.InverseLerp(4f, 11f, -hero.Body.linearVelocity.y);
                float targetY = followHeight + lift - fall * Mathf.Min(.95f, halfY * .2f);
                Vector2 target = new Vector2(BoundedX(pos.x+lead,marginX,viewWidth), Mathf.Max(marginY,targetY));
                // Hold both combatants in frame through a dash or a side switch.
                if (!busy && run.IsBossFight && run.bossActor.Body && !hooked)
                {
                    float bossOffset = run.bossActor.Body.position.x - pos.x;
                    float midpoint = pos.x + Mathf.Clamp(bossOffset * .38f, -halfX * .40f, halfX * .40f);
                    target.x = BoundedX(midpoint + lead * .22f,marginX,viewWidth);
                }
                center = snap ? target : Vector2.SmoothDamp(center,target,ref smoothVelocity,
                    hooked ? followTime * .6f : followTime,Mathf.Infinity,dt);
                // Leave room for the landing and the quick bar on long drops down the mine shafts.
                if (run.OnJourneyBoard && stage.role != StageRole.Retreat)
                {
                    float ceiling = pos.y + halfY * .5f;
                    if (center.y > ceiling)
                    {
                        center.y = ceiling;
                        smoothVelocity.y = Mathf.Max(smoothVelocity.y, hero.Body.linearVelocity.y);
                    }
                }
                Vector2 offset = Vector2.zero;
                if (activeHit)
                {
                    float t = impactAge / hitSeconds;
                    float wave = Mathf.Cos(t*Mathf.PI*2.1f) * (1-t)*(1-t);
                    offset = hitDirection * (amplitude*wave);
                    impactAge += dt;
                    if (impactAge >= hitSeconds) activeHit = false;
                }
                view.transform.position = new Vector3(BoundedX(center.x+offset.x,marginX,viewWidth),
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
            private PlayerActor2D controller;
            private Progress state;
            private Page page;
            private int cursor = -1;
            private bool shown, shopping;
            private bool initializedEconomy, newSatchel = true;
            private CampaignEconomy runtimeEconomy;
            private float messageRemaining;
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
                    // Each spawned prefab owns its runtime settings independently.
                    basis = hero.Data.Clone();
                    controller = hero.GetComponent<PlayerActor2D>();
                    controller.Loadout.Configure(basis);
                    ApplyStats();
                    hero.RestoreFullHealth();
                    run.RefreshHealthHud(hero);
                    Publish();
                    Render();
                }
                bool visibleHud = !shown && !run.IsBusy && !hero.IsDead;
                // Dialogue and verdicts hide both the loot toast and the satchel.
                if (message.Length != 0 && (visibleHud || shown))
                {
                    messageRemaining -= Time.unscaledDeltaTime;
                    if (messageRemaining <= 0f)
                    {
                        message = "";
                        view.toast.text = view.status.text = "";
                    }
                }
                if (view.hud.activeSelf != visibleHud) view.hud.SetActive(visibleHud);
                var keyboard = Keyboard.current;
                if (keyboard != null && (keyboard.iKey.wasPressedThisFrame ||
                    (shown && keyboard.escapeKey.wasPressedThisFrame))) { Toggle(); return; }
                if (shown) { if (keyboard != null) Navigate(keyboard); return; }
                if (run.IsBusy || !controller.isActiveAndEnabled || !controller.ControlsEnabled || hero.IsDead) return;
                if (keyboard != null)
                {
                    if (keyboard.digit1Key.wasPressedThisFrame) Use(state.quick[0]);
                    if (keyboard.digit2Key.wasPressedThisFrame) Use(state.quick[1]);
                    if (keyboard.digit3Key.wasPressedThisFrame) Use(state.quick[2]);
                }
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
                controller.Loadout.Apply(
                    state.stats[1] * economy.healthPerPoint + GearPower(1) * 2,
                    (GearPower(0) + 1) / 2,
                    state.stats[2] * economy.speedPerPoint + GearPower(3) * .08f,
                    state.stats[0] + GearPower(2), state.skillRanks, state.skills);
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
                if (item == 1) controller.Loadout.BoostStrength(economy.effectSeconds, 3);
                if (item == 2) controller.Loadout.BoostSpeed(economy.effectSeconds, 1.25f);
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
                message = text; messageRemaining = 4f;
                view.toast.text = view.status.text = message;
            }
            private void Store(string text)
            {
                PlayerPrefs.SetString(SaveKey, JsonUtility.ToJson(state));
                PlayerPrefs.Save();
                ApplyStats();
                run.RefreshHealthHud(hero);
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
                view.slots.Refresh(state.level, state.gold, state.quick, state.stock, economy.potionNames, view.icons);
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
            internal readonly JourneyHud.QuickSlots slots;
            public Button[] tabs, cards;
            public Image[] cardIcons;
            public Text[] cardNames, cardDetails;
            public Sprite[] icons;
            public int CurrentTab { get; private set; }
            public int FocusedCard { get; private set; } = -1;

            private bool quickBarRaised;

            internal void PlaceQuickBar(bool raised)
            {
                if (quickBarRaised == raised) return;
                quickBarRaised = raised;
                // Both controls share a top-left pivot. Leave room for the loot toast above them.
                void Place(RectTransform item)
                {
                    var anchor = new Vector2(.5f, raised ? 1 : 0);
                    item.anchorMin = item.anchorMax = anchor;
                    item.anchoredPosition = new Vector2(item.anchoredPosition.x, raised ? -78f : 71f);
                }
                Place((RectTransform)quickBar.transform.parent);
                Place((RectTransform)open.transform);
            }

            public CampaignSatchelView(Transform root, Sprite[] icons)
            {
                this.root=root; this.icons=icons;
                hud=root.Find("빠른 슬롯").gameObject;
                open=hud.transform.Find("가방 열기").GetComponent<Button>();
                quickBar=hud.transform.Find("소지품/슬롯과 수량").GetComponent<Text>();
                slots = new JourneyHud.QuickSlots(quickBar, open);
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
                // The UI input module moves focus once. Keep both directions cyclic.
                static Navigation Wrap(Button other) => new Navigation
                {
                    mode = Navigation.Mode.Explicit, selectOnUp = other, selectOnDown = other
                };
                resume.navigation = Wrap(title);
                title.navigation = Wrap(resume);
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
                        run.SetInventoryOpen(true); paused=true;
                        Cursor.lockState=CursorLockMode.None; Cursor.visible=true;
                        panel.SetActive(true); Pick(0);
                    }
                    return;
                }
                if(key.escapeKey.wasPressedThisFrame || key.xKey.wasPressedThisFrame) { Close();return; }
                var events = EventSystem.current;
                if (events && events.sendNavigationEvents && events.currentInputModule)
                {
                    var focus = events.currentSelectedGameObject;
                    if (focus != resume.gameObject && focus != title.gameObject)
                    {
                        Pick(0);
                        return;
                    }
                    selected = focus == title.gameObject ? 1 : 0;
                }
                else if(key.upArrowKey.wasPressedThisFrame || key.downArrowKey.wasPressedThisFrame)Pick(1-selected);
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
                paused=false; Cursor.lockState=previousLock;Cursor.visible=previousCursor;
                panel.SetActive(false);run.SetInventoryOpen(false);
            }
            private void Leave() { if(paused){Close();run.ReturnToTitle();} }
            public void Dispose() { if(paused){Cursor.lockState=previousLock;Cursor.visible=previousCursor;} }
        }
        #endregion

        #region Presentation signals
        private ObjectActor2D previousAudioActor;
        private Object lastAudioRoom;
        private int currentChapter, currentTrack = int.MinValue, currentPulse=-1;
        private bool combatWasActive;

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
            bool closeCombat = fighting;
            if (fighting && OnJourneyBoard && ActiveStage.routeSection.allowExitWithEnemies)
            {
                closeCombat = false;
                // Keep the percussion through brief retreats, without pulsing for distant floors.
                float range = currentPulse == chapter ? 10f : 7f;
                foreach (var enemy in enemies)
                    if (enemy && !enemy.IsDead && (enemy.transform.position - Player.transform.position).sqrMagnitude < range * range)
                    { closeCombat = true; break; }
            }
            bool newRoom = ActiveStage != lastAudioRoom;
            bool boss = IsBossFight && (!IsBusy || (!newRoom && currentTrack==-chapter));
            int track = ending>0 ? 10+ending : boss ? -chapter : chapter;
            if (currentTrack!=track) {
                EmitGameSignal(ending>0 ? "Ending."+ending : boss ? "Boss."+chapter : "Chapter."+chapter,Player.gameObject);
                currentTrack=track;
            }
            int pulse = closeCombat && !IsBusy && !boss && ending==0 && chapter<=4 ? chapter : 0;
            if (currentPulse!=pulse) { EmitGameSignal(pulse==0?"Pulse.Stop":"Pulse."+pulse,Player.gameObject); currentPulse=pulse; }
            if (!newRoom && combatWasActive && !fighting && !ActiveStage.IsSummit) EmitGameSignal("Room.Clear",Player.gameObject);
            combatWasActive=fighting; lastAudioRoom=ActiveStage; currentChapter=chapter;
            previousAudioActor=Player;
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
        private PlayerActor2D introPlayer;
        private PlayerActor2D.OpeningMotor IntroMotor => introPlayer ? introPlayer.Opening : null;
        private Button fresh, resume, options, volume;
        private GameObject titleMenu, settings;
        private Text volumeCaption, screenCaption;
        private readonly List<(Button button, UnityEngine.Events.UnityAction action)> introListeners =
            new List<(Button, UnityEngine.Events.UnityAction)>();
        private sealed class OpeningPromptBinding
        {
            public EventConditionRegion2D Region;
            public EventSO.ConditionGroupData DisplayCondition;
            public CanvasGroup Group;
            public float AuthoredAlpha;
            public bool AddedGroup;
        }
        private readonly List<OpeningPromptBinding> openingPrompts = new List<OpeningPromptBinding>();
        private bool starting;
        private RectTransform menuCursor;
        private WinterTitleGraphic winterTitle;
        private GameObject highlightedButton;
        private const string VolumePref = "Dotorious.Settings.Volume", ScreenPref = "Dotorious.Settings.Fullscreen";
        private Vector3 followVelocity;
        public bool IntroFollow { get; set; }
        private bool introMoveAllowed, introDashAllowed;
        public bool IntroMoveAllowed
        {
            get => introMoveAllowed;
            set { introMoveAllowed=value; if (IntroMotor != null) IntroMotor.IntroMoveAllowed=value; }
        }
        public bool IntroDashAllowed
        {
            get => introDashAllowed;
            set { introDashAllowed=value; if (IntroMotor != null) IntroMotor.IntroDashAllowed=value; }
        }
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
            introPlayer = introBody ? introBody.GetComponent<PlayerActor2D>() : null;
            if (!introBody || !introCamera || !introVisual || !introPlayer) {
                Debug.LogError("프롤로그 EventSO의 플레이어, 카메라, 비주얼 연결을 확인하세요.", cfg);
                return;
            }
            introAnimator = introVisual.GetComponentInChildren<Animator>(true);
            introRoute = Find("IntroPlayableRoute")?.transform;
            villageLight = new CampaignLighting();
            if (introRoute && introRoute.parent) villageLight.Village(introRoute.parent);
            villageLight.Track(introPlayer);
            introMotionRenderer = introVisual.GetComponentInChildren<SpriteRenderer>(true);
            introPlayer.GameSignal = EmitGameSignal;
            introPlayer.ConfigureOpening(new PlayerActor2D.OpeningSettings
            {
                route=introRoute, visual=introVisual, obstacles=cfg.openingObstacles,
                gravity=cfg.gravity, stride=cfg.openingStride
            }, () => SetGlobals(cfg.movementSignal,true), () => SetGlobals(cfg.dashSignal,true));
            IntroMotor.IntroMoveAllowed=IntroMoveAllowed;
            IntroMotor.IntroDashAllowed=IntroDashAllowed;
            BindOpeningPrompts(scene, Find);
            titleMenu = Find(cfg.title);
            if (titleMenu) winterTitle = WinterTitleGraphic.Attach(titleMenu.transform);
            menuCursor = Find("IntroNewGameHighlight")?.transform as RectTransform;
            if (menuCursor) menuCursor.gameObject.SetActive(true);
            highlightedButton = null;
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
            villageLight?.Dispose();
            villageLight = null;
            foreach (var prompt in openingPrompts)
            {
                if (!prompt.Group) continue;
                prompt.Group.alpha = prompt.AuthoredAlpha;
                if (prompt.AddedGroup) Destroy(prompt.Group);
            }
            openingPrompts.Clear();
            foreach (var link in introListeners) if (link.button) link.button.onClick.RemoveListener(link.action);
            introListeners.Clear();
            introPlayer = null; introMotionRenderer = null; introRoute = null;
            introBody = null; introCamera = null; introVisual = null; introBackdrop = null; introAnimator = null;
            titleMenu = null; settings = null; starting = false;
            menuCursor = null;
            if (winterTitle) Destroy(winterTitle.gameObject);
            winterTitle = null;
            highlightedButton = null;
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
                else if (EventSystem.current && (keys.zKey.wasPressedThisFrame || keys.spaceKey.wasPressedThisFrame || keys.numpadEnterKey.wasPressedThisFrame))
                {
                    var selected = EventSystem.current.currentSelectedGameObject;
                    var button = selected ? selected.GetComponent<Button>() : settings.activeSelf ? volume : fresh;
                    if (button && !button.transform.IsChildOf(titleMenu.transform)) return;
                    if (button && button.isActiveAndEnabled && button.IsInteractable()) button.onClick.Invoke();
                }
            }
        }

        partial void IntroFixedUpdate() { }
        partial void IntroLateUpdate()
        {
            UpdateOpeningPrompts();
            if (!starting && menuCursor && titleMenu && titleMenu.activeInHierarchy && EventSystem.current)
            {
                var selected = EventSystem.current.currentSelectedGameObject;
                if (!selected || !selected.transform.IsChildOf(titleMenu.transform))
                    selected = (settings.activeSelf ? volume : fresh).gameObject;
                if (selected != highlightedButton && selected.TryGetComponent<Button>(out var button) && button.IsInteractable())
                {
                    if (highlightedButton && !settings.activeSelf) EmitGameSignal("Menu.Navigate", selected);
                    highlightedButton = selected;
                    if (winterTitle) winterTitle.Select((RectTransform)button.transform);
                    menuCursor.position = button.transform.TransformPoint(Vector3.left * 94);
                }
            }
            villageLight?.Tick();
            if (introCamera)
            {
                var cfg = PresentationSettings;
                if (IntroFollow && !IsCameraMovementControlled(introCamera))
                    introCamera.transform.position = Vector3.SmoothDamp(introCamera.transform.position,
                        introBody.transform.position + cfg.cameraOffset, ref followVelocity,cfg.followTime);
                else followVelocity = Vector3.zero;
                if (introBackdrop) introBackdrop.position = Vector3.right * ((introCamera.transform.position.x - cfg.openingX) * cfg.parallax);
            }
            UpdateCampaignAudio();
        }

        private void BindOpeningPrompts(Scene scene, Func<string, GameObject> find)
        {
            foreach (var root in scene.GetRootGameObjects())
            foreach (var region in root.GetComponentsInChildren<EventConditionRegion2D>(true))
            {
                var evt = region.Event;
                int index = region.ConditionIndex;
                if (!evt || !evt.UseCondition || !region.Actor || region.Actor.attachedRigidbody != introBody ||
                    evt.Conditions == null || index < 0 || index >= evt.Conditions.Length ||
                    evt.ConditionSteps == null || index >= evt.ConditionSteps.Length) continue;
                var condition = evt.Conditions[index];
                if (!UsesCurrent2DContact(condition) ||
                    (condition.Checks & EventSO.ConditionChecks.InputKey) == 0) continue;

                // Keep the authored EventSO and its activation schedule untouched.
                // Only the rendering of its leading interaction prompt is gated.
                var display = JsonUtility.FromJson<EventSO.ConditionGroupData>(JsonUtility.ToJson(condition));
                display.Checks &= ~EventSO.ConditionChecks.InputKey;
                foreach (string target in LeadingOpeningPrompts(evt.ConditionSteps[index]))
                {
                    var prompt = find(target);
                    if (!prompt || !prompt.GetComponent<RectTransform>() ||
                        openingPrompts.Any(binding => binding.Group && binding.Group.gameObject == prompt)) continue;
                    var group = prompt.GetComponent<CanvasGroup>();
                    bool added = !group;
                    if (added) group = prompt.AddComponent<CanvasGroup>();
                    openingPrompts.Add(new OpeningPromptBinding
                    {
                        Region = region, DisplayCondition = display, Group = group,
                        AuthoredAlpha = group.alpha, AddedGroup = added
                    });
                    group.alpha = 0f;
                }
            }
            UpdateOpeningPrompts();
        }

        private static IEnumerable<string> LeadingOpeningPrompts(EventSO.EventStep step)
        {
            var visited = new HashSet<EventSO.EventStep>();
            while (step != null && step.Flags != null && visited.Add(step))
            {
                if (step.Flags.IsObjects && step.Objects != null && step.Objects.IsDisableObject &&
                    step.Objects.DisableObject?.DisableObjectNames != null)
                    foreach (string target in step.Objects.DisableObject.DisableObjectNames)
                        if (!string.IsNullOrEmpty(target) && target.EndsWith("Prompt", StringComparison.Ordinal))
                            yield return target;

                // Later tutorial prompts belong to other phases, not this interaction.
                if (step.Flags.IsSpeeches || step.Flags.IsWait || step.Flags.IsWaitUntilCondition ||
                    step.Flags.IsChoice || !step.Flags.IsEventExe || step.EventExe == null ||
                    step.EventExe.UseCondition || step.EventExe.ConditionSteps == null ||
                    step.EventExe.ConditionSteps.Length == 0) yield break;
                step = step.EventExe.ConditionSteps[0];
            }
        }

        private void UpdateOpeningPrompts()
        {
            foreach (var prompt in openingPrompts)
            {
                if (!prompt.Group) continue;
                bool visible = prompt.Group.gameObject.activeInHierarchy && prompt.Region &&
                    prompt.Region.isActiveAndEnabled && prompt.Region.Actor &&
                    EventCollisionTracker.AreCurrentlyTouching2D(prompt.Region.Actor.gameObject, prompt.Region.gameObject) &&
                    EvaluateConditionGroup(prompt.DisplayCondition, gameObject);
                prompt.Group.alpha = visible ? prompt.AuthoredAlpha : 0f;
            }
        }

        private void StartOpening()
        {
            if (starting) return;
            EmitGameSignal("Menu.Select", fresh.gameObject);
            if (winterTitle) winterTitle.FadeOut();
            if (menuCursor) menuCursor.position = fresh.transform.TransformPoint(Vector3.left * 94);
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
            if (!TryEnterSceneSection(PresentationSettings.campaignScene))
                SceneManager.LoadScene(PresentationSettings.campaignScene);
        }
        private void ShowOpeningSettings(bool visible)
        {
            EmitGameSignal("Menu.Navigate", options.gameObject);
            highlightedButton = null;
            if (menuCursor) menuCursor.gameObject.SetActive(!visible);
            fresh.gameObject.SetActive(!visible);
            options.transform.parent.gameObject.SetActive(!visible);
            settings.SetActive(visible);
            if (visible) RefreshOpeningCaptions();
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject((visible ? volume : options).gameObject);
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

        #region Opening controls
        public bool IntroAutoStep
        {
            get => IntroMotor == null || IntroMotor.IntroAutoStep;
            set { if (IntroMotor != null) IntroMotor.IntroAutoStep=value; }
        }
        public int IntroDashCount => IntroMotor?.IntroDashCount ?? 0;
        public void SetIntroHorizontal(float value) => IntroMotor?.SetIntroHorizontal(value);
        public void RequestIntroDash() => IntroMotor?.RequestIntroDash();
        public void RequestIntroJump() => IntroMotor?.RequestIntroJump();
        public void SimulateIntroControls(float dt) => IntroMotor?.SimulateIntroControls(dt);
        private void ResetOpeningMotion()
        {
            followVelocity=Vector3.zero;
            IntroFollow=IntroMoveAllowed=IntroInteractAllowed=IntroAttackAllowed=IntroDashAllowed=false;
            starting=false;
        }
        #endregion
    }
}
