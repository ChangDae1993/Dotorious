using System;
using System.Collections;
using System.Linq;
using JYW.Game.EventPlay;
using JYW.Game.ObjectMaker;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Dotorious.StoryIntro.Tests
{
    public sealed class ContinuousOpeningKeyboardProof
    {
        private const string Intro = "Dotorious_SB002_SB006";
        private const string Checkpoint = "Dotorious.Campaign.Checkpoint.1";
        private const string Inventory = "Dotorious.Campaign.Satchel.1";
        private static readonly Key[] Released = Array.Empty<Key>();
        private static readonly Key[] Right = { Key.RightArrow };
        private static readonly Key[] Left = { Key.LeftArrow };
        private static readonly Key[] RightJump = { Key.RightArrow, Key.C };
        private static readonly Key[] RightSprint = { Key.RightArrow, Key.LeftShift };
        private static readonly Key[] LeftSprint = { Key.LeftArrow, Key.LeftShift };
        private static readonly Key[] Confirm = { Key.Z };
        private static readonly Key[] Advance = { Key.X };
        private const float PollSeconds = .025f;
        private Keyboard keyboard;
        private Key[] held = Released;
        private Rigidbody2D dot;
        private AllinOneManager manager;
        private string priorCheckpoint, priorInventory;
        private float priorCapture, priorScale, start, nextJump;
        private int edgeCount;
        private InputSettings.BackgroundBehavior priorBackground;
        private InputSettings.EditorInputBehaviorInPlayMode priorEditorInput;

        [UnitySetUp]
        public IEnumerator Setup()
        {
            priorCheckpoint = PlayerPrefs.HasKey(Checkpoint) ? PlayerPrefs.GetString(Checkpoint) : null;
            priorInventory = PlayerPrefs.HasKey(Inventory) ? PlayerPrefs.GetString(Inventory) : null;
            var input = InputSystem.settings;
            priorBackground = input.backgroundBehavior;
            priorEditorInput = input.editorInputBehaviorInPlayMode;
            input.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            input.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            priorCapture = Time.captureDeltaTime;
            priorScale = Time.timeScale;
            Time.captureDeltaTime = 0;
            Time.timeScale = 1;
            held = Released;
            edgeCount = 0;
            nextJump = 0;
            start = Time.realtimeSinceStartup;

            yield return SceneManager.LoadSceneAsync(Intro, LoadSceneMode.Single);
            keyboard = InputSystem.AddDevice<Keyboard>();
            keyboard.MakeCurrent();
            yield return WaitFor(() => (manager = AllinOneManager.Instance) && GameObject.Find("IntroTitle"), "Title");
            Assert.AreEqual(1, Resources.FindObjectsOfTypeAll<AllinOneManager>().Count(m => m.gameObject.scene.IsValid() && m.isActiveAndEnabled));
            Assert.IsNull(GameObject.Find("2DObjectMakerAutoRunner"), "The campaign owns scene spawning.");
            dot = GameObject.Find("IntroDot").GetComponent<Rigidbody2D>();
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            // Loading the game can replace the runner's original scene.
            // Keep a valid scene active while the campaign and its save listeners shut down.
            var clean = SceneManager.CreateScene("Opening Keyboard Test Cleanup");
            SceneManager.SetActiveScene(clean);
            foreach (string name in new[] { Intro, "AcornCampaign", "Presentation" })
            {
                var scene = SceneManager.GetSceneByName(name);
                if (scene.IsValid() && scene.isLoaded) yield return SceneManager.UnloadSceneAsync(scene);
            }
            RestorePref(Checkpoint, priorCheckpoint);
            RestorePref(Inventory, priorInventory);
            PlayerPrefs.Save();
            Time.captureDeltaTime = priorCapture;
            Time.timeScale = priorScale;
            InputSystem.settings.backgroundBehavior = priorBackground;
            InputSystem.settings.editorInputBehaviorInPlayMode = priorEditorInput;
        }

        private static void RestorePref(string key, string prior)
        {
            if (prior == null) PlayerPrefs.DeleteKey(key);
            else PlayerPrefs.SetString(key, prior);
        }

        private bool Flag(string key) => manager && manager.GetGlobal<bool>("Dotorious.Intro." + key);

        private void Keys(Key[] next)
        {
            if (next.SequenceEqual(held)) return;
            edgeCount += next.Count(key => !held.Contains(key));
            held = next;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(next));
        }

        private string State()
        {
            var hero = manager ? manager.Player : null;
            return $"t={Time.realtimeSinceStartup-start:F2}s pos={(dot ? dot.position : hero ? hero.Body.position : Vector2.zero)} " +
                   $"stage={(hero ? manager.ActiveStage.number : Intro)} HP={(hero ? hero.CurrentHealth : 0)} " +
                   $"inputs={edgeCount} held={string.Join("+", held)}";
        }

        private void Mark(string label) => Debug.Log("OPENING_KEYBOARD " + label + " " + State());

        private IEnumerator WaitFor(Func<bool> reached, string label, Func<Key[]> input = null, float limit = 26f)
        {
            float deadline = Time.realtimeSinceStartup + limit;
            while (!reached() && Time.realtimeSinceStartup < deadline)
            {
                Keys(input == null ? Released : input());
                yield return new WaitForSecondsRealtime(PollSeconds);
            }
            Assert.That(reached(), Is.True, label + " " + State());
            Keys(Released);
            yield return null;
            Mark(label);
        }

        private IEnumerator Press(Key[] keys)
        {
            Keys(keys);
            yield return new WaitForSecondsRealtime(.07f);
            Keys(Released);
            yield return new WaitForSecondsRealtime(.07f);
        }

        private Key[] WalkPastLedge()
        {
            if (dot.position.x >= 28.8f && dot.position.x < 31f && Time.realtimeSinceStartup >= nextJump)
            {
                nextJump = Time.realtimeSinceStartup + .40f;
                return RightJump;
            }
            return Right;
        }

        private IEnumerator Talk(string npc, Func<bool> finished)
        {
            var region = Object.FindObjectsByType<EventConditionRegion2D>().Single(r => r.Event.name == npc);
            var zone = region.GetComponent<BoxCollider2D>();
            string promptName = npc == "SB003_ResidentTalk" ? "IntroResidentPrompt" : "IntroKeeperPrompt";
            var prompt = dot.gameObject.scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                .Single(item => item.name == promptName).gameObject;
            var group = prompt.GetComponent<CanvasGroup>();
            Assert.That(group, Is.Not.Null, npc + " prompt has a contact visibility gate");
            Assert.That(prompt.activeSelf, Is.True, "The EventSO still owns prompt activation.");

            // Move out and back using real keyboard input. Merely seeing the discovery
            // cinematic must not advertise an interaction outside the actual collider.
            float outsideX = zone.bounds.min.x - region.Actor.bounds.extents.x - .35f;
            yield return WaitFor(() => dot.position.x <= outsideX, npc + " before contact", () => Left);
            yield return WaitFor(() => !region.Actor.IsTouching(zone) && group.alpha == 0f,
                npc + " prompt hidden outside contact");
            Assert.That(prompt.activeSelf, Is.True, "Rendering must not replace EventSO SetActive scheduling.");
            yield return Press(Confirm);
            Assert.That(Object.FindObjectsByType<PortraitSpeechCanvas>()
                .SelectMany(canvas => canvas.GetComponentsInChildren<Text>())
                .Any(text => !string.IsNullOrEmpty(text.text)), Is.False,
                npc + " outside Z must not start the dialogue");
            yield return WaitFor(() => region.Actor.IsTouching(zone), npc + " contact",
                () => zone.bounds.center.x < dot.position.x ? Left : Right);
            yield return WaitFor(() => group.alpha > .99f, npc + " prompt visible inside contact");
            yield return WaitFor(() => dot.position.x <= outsideX, npc + " leave contact", () => Left);
            yield return WaitFor(() => !region.Actor.IsTouching(zone) && group.alpha == 0f,
                npc + " prompt hides again on exit");
            Assert.That(prompt.activeSelf, Is.True);
            yield return WaitFor(() => region.Actor.IsTouching(zone), npc + " reenter contact", () => Right);
            yield return WaitFor(() => group.alpha > .99f, npc + " prompt returns on reentry");
            yield return Press(Confirm);
            yield return WaitFor(() =>
            {
                var portrait = Object.FindFirstObjectByType<PortraitSpeechCanvas>();
                return portrait && portrait.GetComponentsInChildren<Text>().Any(t => !string.IsNullOrEmpty(t.text));
            }, npc + " portrait");
            yield return WaitFor(() => group.alpha == 0f, npc + " prompt hidden during dialogue");

            float nextPress = Time.realtimeSinceStartup + .35f;
            bool useZ = false;
            yield return WaitFor(finished, npc + " finished", () =>
            {
                if (Time.realtimeSinceStartup < nextPress) return Released;
                nextPress = Time.realtimeSinceStartup + .34f;
                useZ = !useZ;
                return useZ ? Confirm : Advance;
            });
        }

        private IEnumerator HomeToResident()
        {
            yield return Press(Confirm);
            yield return WaitFor(() => Flag("NewGame") && manager.IntroMoveAllowed, "SB002 home");
            yield return WaitFor(() => Flag("TracksSeen"), "SB003 tracks", () => Right);
            yield return WaitFor(() => Flag("ResidentReady"), "SB003 arrival", () => Right);
            yield return Talk("SB003_ResidentTalk", () => manager.IntroDashAllowed);
        }

        [UnityTest]
        public IEnumerator TitleNavigationKeepsSelectionAndReturnsFromSettings()
        {
            var logo = GameObject.Find("IntroLogo").GetComponent<Image>();
            Assert.That(logo.sprite, Is.Not.Null);
            Assert.IsTrue(logo.preserveAspect);
            var title = GameObject.Find("IntroTitle").transform;
            var cursor = title.Find("IntroNewGameHighlight");
            var settings = title.Find("IntroOtherMenu/Settings");
            var events = UnityEngine.EventSystems.EventSystem.current;
            var resume = title.Find("IntroOtherMenu/Continue").GetComponent<Button>();
            yield return Press(new[] { Key.DownArrow });
            if (resume.IsInteractable())
            {
                Assert.AreEqual(resume.gameObject, events.currentSelectedGameObject);
                yield return Press(new[] { Key.DownArrow });
            }
            Assert.AreEqual(settings.gameObject, events.currentSelectedGameObject);
            yield return null;
            yield return null;
            Assert.That(cursor.position.y, Is.EqualTo(settings.position.y).Within(1));
            yield return Press(Confirm);
            Assert.IsFalse(cursor.gameObject.activeInHierarchy);
            Assert.AreEqual("Volume", events.currentSelectedGameObject.name);
            yield return Press(new[] { Key.Escape });
            Assert.AreEqual(settings.gameObject, events.currentSelectedGameObject);
            Assert.IsTrue(cursor.gameObject.activeInHierarchy);
            Assert.IsFalse(Flag("NewGame"));
        }

        [UnityTest]
        public IEnumerator ContinueAtTheLeverPausesAndReleasesTheHookWithoutCastingTheHammer()
        {
            // Setup and TearDown preserve the player's existing checkpoint and equipment.
            PlayerPrefs.SetString(Checkpoint, "{\"stage\":4}");
            yield return SceneManager.LoadSceneAsync(Intro, LoadSceneMode.Single);
            yield return WaitFor(() => (manager = AllinOneManager.Instance) && GameObject.Find("IntroTitle"), "Continue title");
            var resume = GameObject.Find("IntroOtherMenu/Continue").GetComponent<Button>();
            Assert.That(resume.IsInteractable(), Is.True);
            UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(resume.gameObject);
            yield return Press(Confirm);
            yield return WaitFor(() => manager.ActiveStage && manager.ActiveStage.number == "1-4" &&
                manager.Player && !manager.IsBusy, "Resume lever checkpoint");
            var hero = manager.Player.GetComponent<PlayerActor2D>();
            yield return WaitFor(() => hero.IsGrounded && hero.ControlsEnabled, "Lever route ready");
            yield return Press(new[] { Key.I });
            Assert.IsTrue(manager.IsBusy);
            Assert.AreEqual(0, Time.timeScale);
            yield return Press(new[] { Key.Escape });
            Assert.IsFalse(manager.IsBusy, "Closing the satchel must not also open pause.");
            Assert.AreEqual(1, Time.timeScale);
            yield return WaitFor(() => hero.ControlsEnabled, "Satchel releases input");
            var hook = new[] { hero.Data.player.boardAbilityKey };
            // Use a fixed number of frames for the short pull, even on a slow test runner.
            Time.captureDeltaTime = 1f / 60f;
            IEnumerator TapFrame(Key[] command)
            {
                Keys(command);
                yield return null;
                Keys(Released);
                yield return null;
            }
            yield return TapFrame(hook);
            Assert.IsTrue(hero.Mobility.IsGrappling);
            yield return TapFrame(new[] { Key.Escape });
            Vector2 suspended = hero.Body.position;
            Assert.AreEqual(0, Time.timeScale);
            yield return TapFrame(hook);
            Assert.IsTrue(hero.Mobility.IsGrappling);
            Assert.AreEqual(suspended, hero.Body.position);
            var menu = UnityEngine.EventSystems.EventSystem.current;
            Assert.AreEqual("계속하기", menu.currentSelectedGameObject.name);
            yield return TapFrame(new[] { Key.UpArrow });
            Assert.AreEqual("타이틀로", menu.currentSelectedGameObject.name);
            yield return TapFrame(new[] { Key.DownArrow });
            Assert.AreEqual("계속하기", menu.currentSelectedGameObject.name);
            yield return TapFrame(Confirm);
            Assert.AreEqual(1, Time.timeScale);
            Assert.IsTrue(hero.Mobility.IsGrappling);
            yield return TapFrame(hook);
            Assert.IsFalse(hero.Mobility.IsTraveling);
            Assert.IsTrue(hero.ControlsEnabled && hero.Body.simulated);
            Assert.IsFalse(hero.IsAttacking);
            Assert.AreEqual(1, Time.timeScale);
        }

        [UnityTest]
        public IEnumerator CampaignMusicUsesOneVoiceDuringBattleAndInterruptedTransitions()
        {
            // The lever checkpoint has living enemies and previously started an
            // independent percussion loop when its opening dialogue finished.
            PlayerPrefs.SetString(Checkpoint, "{\"stage\":4}");
            yield return SceneManager.LoadSceneAsync(Intro, LoadSceneMode.Single);
            yield return WaitFor(() => (manager = AllinOneManager.Instance) && GameObject.Find("IntroTitle"), "Title");
            GameObject.Find("IntroOtherMenu/Continue").GetComponent<Button>().onClick.Invoke();
            yield return WaitFor(() => manager.Player && !manager.IsBusy, "Lever encounter");
            Assert.Greater(manager.LivingCount, 0);
            var voices = new System.Collections.Generic.List<AudioSource>();
            AudioSource LiveScore()
            {
                manager.GetComponentsInChildren(false, voices);
                AudioSource active = null;
                foreach (var voice in voices)
                {
                    if (!voice.isPlaying || !voice.loop || !voice.clip ||
                        (voice.name != "Music" && voice.name != "Ambience")) continue;
                    Assert.IsNull(active, "Concurrent campaign loops at " + voice.clip.name);
                    active = voice;
                }
                return active;
            }
            yield return WaitFor(() => LiveScore() && LiveScore().volume > .01f, "Chapter music");
            AudioSource score = LiveScore();
            Assert.AreEqual("WinterPrelude", score.clip.name);
            float finish = Time.realtimeSinceStartup + .6f;
            while (Time.realtimeSinceStartup < finish)
            {
                Assert.AreSame(score, LiveScore());
                yield return null;
            }
            int position = score.timeSamples;
            manager.EmitGameSignal("Chapter.1", manager.Player.gameObject);
            yield return null;
            Assert.GreaterOrEqual(score.timeSamples, position, "Same chapter restarted the track");
            manager.EmitGameSignal("Boss.1", manager.Player.gameObject);
            yield return WaitFor(() => LiveScore() && score.clip.name == "SawtoothOverture", "Boss music");
            manager.EmitGameSignal("Chapter.1", manager.Player.gameObject);
            yield return null;
            manager.EmitGameSignal("Chapter.2", manager.Player.gameObject);
            yield return WaitFor(() => LiveScore() && score.clip.name == "SummerCurrent" && score.volume > .5f,
                "Only the last transition should finish");
            Assert.AreSame(score, LiveScore());
        }

        [UnityTest]
        public IEnumerator EmbeddedManagerDoesNotReloadItsOwnScene()
        {
            yield return new WaitForSecondsRealtime(.5f);
            Assert.AreEqual(1, Enumerable.Range(0, SceneManager.sceneCount)
                .Select(SceneManager.GetSceneAt).Count(scene => scene.name == Intro),
                "An embedded manager must not reload its own scene while Awake is running.");
        }

        [UnityTest, Timeout(210000)]
        public IEnumerator NewGameThroughSG001CombatAndBridgeFall()
        {
            yield return HomeToResident();
            yield return WaitFor(() => Flag("DashComplete"), "first sprint", () => RightSprint);
            yield return WaitFor(() => Flag("ForestSeen"), "SB004 damaged forest", WalkPastLedge);
            yield return WaitFor(() => Flag("OutskirtsSeen"), "SB004 outskirts", () => Right);
            yield return WaitFor(() => Flag("KeeperReady"), "SB004 well", () => Right);
            yield return Talk("SB005_KeeperTalk", () => Flag("ReturnReady"));
            yield return WaitFor(() => GameObject.Find("IntroDamagedHouse"), "SB006 return", () => Left);
            yield return WaitFor(() => Flag("SB007Ready"), "SB006 machine reveal");
            var reveal = dot.gameObject.scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                .Single(item => item.name == "IntroMachine").GetComponentInChildren<SpriteRenderer>(true);
            Assert.That(reveal && reveal.sprite, Is.True, "SB006 must reveal the machine's actual artwork.");
            var revealSprite = reveal.sprite;
            var revealScale = reveal.transform.lossyScale;
            var revealSize = Vector2.Scale(revealSprite.bounds.size,
                new Vector2(Mathf.Abs(revealScale.x), Mathf.Abs(revealScale.y)));
            float revealDirection = Mathf.Sign(reveal.transform.right.x) * (reveal.flipX ? -1f : 1f);
            yield return WaitFor(() => (manager = AllinOneManager.Instance) && manager.Player &&
                manager.ActiveStage && manager.ActiveStage.number == "1-0", "SG001 arrival");

            var hero = manager.Player;
            var boss = manager.CampaignRoot.GetComponentsInChildren<ObjectActor2D>().Single(a => a != hero && !a.IsDead);
            yield return WaitFor(() => GameObject.Find("CampaignHUD/Encounter/Boss/Fill") &&
                GameObject.Find("CampaignHUD/Status/Skills/Skill 1"), "Campaign meters");
            var skill = GameObject.Find("CampaignHUD/Status/Skills/Skill 1").GetComponent<Text>();
            Assert.That(skill.text, Does.StartWith(hero.Data.player.attacks[1].key.ToString()));
            Assert.That(boss.SpriteRenderer.sprite, Is.SameAs(revealSprite),
                "SB006's revealed unit must be the same artwork as the boss actually spawned for SG001.");
            var bossScale = boss.SpriteRenderer.transform.lossyScale;
            var bossSize = Vector2.Scale(boss.SpriteRenderer.sprite.bounds.size,
                new Vector2(Mathf.Abs(bossScale.x), Mathf.Abs(bossScale.y)));
            Assert.That(bossSize.x, Is.EqualTo(revealSize.x).Within(revealSize.x * .06f),
                "The reveal and combat must retain the same machine width, allowing its idle animation.");
            Assert.That(bossSize.y, Is.EqualTo(revealSize.y).Within(revealSize.y * .06f),
                "The reveal and combat must retain the same machine height, allowing its idle animation.");
            Assert.That(Mathf.Sign(boss.SpriteRenderer.transform.right.x) *
                (boss.SpriteRenderer.flipX ? -1f : 1f), Is.EqualTo(revealDirection),
                "The revealed machine must face the same way when SG001 combat begins.");
            int initialHealth = boss.CurrentHealth;
            Assert.AreEqual(boss.MaxHealth, initialHealth, "SG-001 starts the duel at full health");
            int previousHealth = initialHealth, contacts = 0;
            bool sawContactFlash = false, sawCameraImpact = false;
            boss.Damaged += hit =>
            {
                if (hit.AppliedDamage <= 0 || hit.Request.Source != hero.gameObject) return;
                sawCameraImpact |= manager.cameraFeel != null && manager.cameraFeel.ImpactWeight > 0f;
                sawContactFlash |= manager.CampaignRoot.GetComponentsInChildren<SpriteRenderer>()
                    .Any(renderer => renderer.enabled && renderer.sprite && renderer.name == "Impact" &&
                        Vector2.Distance(renderer.transform.position, hit.ContactPoint) < .05f);
            };
            bool melee = false;
            float nextAttack = 0;
            yield return WaitFor(() => !boss || boss.IsDead, "SG001 defeated", () =>
            {
                Assert.IsFalse(hero.IsDead, "Player fell during normal combat. " + State());
                if (boss.CurrentHealth < previousHealth) { contacts++; previousHealth = boss.CurrentHealth; }
                float dx = boss.Body.position.x - hero.Body.position.x;
                Key[] direction = dx < 0 ? Left : Right;
                bool move = Mathf.Abs(dx) > 1.05f || hero.IsFacingRight != (dx >= 0);
                if (Time.realtimeSinceStartup < nextAttack) return move ? direction : Released;
                nextAttack = Time.realtimeSinceStartup + .18f;
                melee = !melee;
                var attack = melee ? Confirm : Advance;
                return move ? new[] { direction[0], attack[0] } : attack;
            });
            Assert.Greater(contacts, 0, "Normal keyboard attacks must wound a full-health boss before killing it.");
            Assert.IsTrue(sawContactFlash, "The shipped combat cue should flash on the struck surface.");
            Assert.IsTrue(sawCameraImpact, "The campaign camera must react on a confirmed strike.");

            var bridge = manager.CampaignRoot.GetComponentsInChildren<Transform>(true).Single(t => t.name == "TutorialBridge");
            float top = hero.Body.position.y, bottom = top;
            float nextAdvance = 0;
            bool bridgeOpened = false;
            var bridgeCollider = bridge.GetComponent<Collider2D>();
            Assert.That(bridgeCollider, Is.Not.Null, "The retreat target must be the actual bridge deck.");
            Bounds retreatDeck = bridgeCollider.bounds;
            var fleeingMachine = GameObject.Find("FleeingMachine");
            Assert.That(fleeingMachine, Is.Not.Null, "The defeated boss must visibly retreat before the fall.");
            float pursuitX = fleeingMachine.transform.position.x;
            bool retreatDisappeared = false;
            yield return WaitFor(() =>
            {
                bridgeOpened |= !bridge || !bridge.gameObject.activeInHierarchy;
                var activeHero = manager.Player;
                if (!activeHero || !activeHero.Body) return false;
                bottom = Mathf.Min(bottom, activeHero.Body.position.y);
                return manager.StageIndex == 1 && activeHero.Body.position.y < top - 8f &&
                       activeHero.GetComponent<PlayerActor2D>().IsGrounded;
            }, "1-1 landing", () =>
            {
                var activeHero = manager.Player;
                if (!activeHero || !activeHero.Body) return Released;
                Assert.IsFalse(activeHero.IsDead, "Player fell outside the landing area. " + State());
                if (fleeingMachine && fleeingMachine.activeInHierarchy)
                    pursuitX = fleeingMachine.transform.position.x;
                else if (!retreatDisappeared)
                {
                    Assert.That(pursuitX, Is.InRange(retreatDeck.min.x, retreatDeck.max.x),
                        "The machine's last visible position must be on the bridge, not past the dead end.");
                    retreatDisappeared = true;
                }
                // Follow the visible machine, then its last seen position; do not use the stage exit as a shortcut.
                float delta = pursuitX - activeHero.Body.position.x;
                Key[] move = Mathf.Abs(delta) < .45f ? Released : delta < 0 ? Left : Right;
                if (Time.realtimeSinceStartup < nextAdvance) return move;
                nextAdvance = Time.realtimeSinceStartup + .35f;
                return move.Length == 0 ? Advance : new[] { move[0], Key.X };
            }, 35f);
            Assert.IsTrue(bridgeOpened);
            Assert.Greater(top - bottom, 8f);
            Assert.That(retreatDisappeared, Is.True, "The complete visible machine retreat must be observed.");
            Debug.Log($"OPENING_KEYBOARD SG-001 full HP={initialHealth} intermediate hit confirmations={contacts} drop={top-bottom:F2}m");
        }

        [UnityTest, Timeout(120000)]
        public IEnumerator FirstSprintAtWellWhileFacingHomeStillTriggersTheForest()
        {
            yield return HomeToResident();
            var keeperRegion = Object.FindObjectsByType<EventConditionRegion2D>().Single(r => r.Event.name == "SB005_KeeperTalk");
            float eastOfKeeper = keeperRegion.GetComponent<BoxCollider2D>().bounds.max.x + 1.35f;
            yield return WaitFor(() => dot.position.x > eastOfKeeper, "walk through forest without sprinting", WalkPastLedge);
            Assert.IsFalse(Flag("DashComplete"));
            Assert.IsFalse(Flag("ForestSeen"));
            Assert.IsTrue(GameObject.Find("IntroDashPrompt"));
            yield return WaitFor(() => Flag("DashComplete") && Flag("ForestSeen"), "first sprint toward home at well", () => LeftSprint);
            yield return WaitFor(() => Flag("KeeperReady"), "SB004 well after late sprint");
            Assert.IsFalse(GameObject.Find("IntroDashPrompt"));
        }
    }
}
