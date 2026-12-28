#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using Dotorious.Campaign;
using JYW.Game.ObjectMaker;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using Target = JYW.Game.ObjectMaker.PlayerActor2D.MobilityTarget;
using Result = JYW.Game.ObjectMaker.PlayerActor2D.MobilityInputResult;

namespace Dotorious.StoryIntro.Tests
{
    public sealed class JourneyGrappleTests : InputTestFixture
    {
        private GameObject root;
        private Transform midbossBridge;
        private CampaignStage afterBridge;
        private Keyboard keyboard;
        private PlayerActor2D player;
        private Target[] targets;
        private float gravity, sole, priorScale;

        [SetUp]
        public void CreateBoard()
        {
            priorScale = Time.timeScale;
            Time.timeScale = 1;
            keyboard = InputSystem.AddDevice<Keyboard>();
            keyboard.MakeCurrent();
            var journey = AssetDatabase.LoadAssetAtPath<CampaignGameEvent>("Assets/Events/EventSO/Settings/Journey.asset");
            var stage = journey.stages.Single(s => s.number == "1-4");
            root = new GameObject("Journey grapple fixture");
            var terrain = Object.Instantiate(stage.terrain, new Vector2(stage.width, stage.terrainHeight) * .5f, Quaternion.identity, root.transform);
            afterBridge = journey.stages.Single(s => s.number == "1-7");
            midbossBridge = terrain.transform.Find(journey.midbossBridgeName);
            player = Object.Instantiate(journey.playerPrefab, stage.start, Quaternion.identity, root.transform).GetComponent<PlayerActor2D>();
            gravity = player.Body.gravityScale;
            targets = journey.mobilityPoints.Select(p =>
            {
                var marker = p.kind == CampaignMobilityKind.Grapple ? journey.grappleMarker : journey.burrowMarker;
                var instance = Object.Instantiate(marker, p.position + p.markerOffset, Quaternion.identity, root.transform);
                return new Target
                {
                    tether = instance.transform.Find("Tether")?.GetComponent<LineRenderer>(),
                    point = new PlayerActor2D.MobilityPoint
                    {
                        kind = (PlayerActor2D.MobilityKind)p.kind, position = p.position, destination = p.destination,
                        approach = p.approach, tuckWidth = p.tuckWidth, releaseInAir = p.releaseInAir, chainOnHold = p.chainOnHold
                    }
                };
            }).ToArray();
            Physics2D.SyncTransforms();
            sole = player.Body.position.y - player.BodyCollider.bounds.min.y;
        }

        [TearDown]
        public void RemoveBoard()
        {
            if (root) Object.DestroyImmediate(root);
            Time.timeScale = priorScale;
        }

        private Target At(float x) => targets.Single(t => Mathf.Abs(t.point.position.x - x) < .02f);

        private void StartAt(float x, float y)
        {
            // Mirror the campaign's collapsed bridge at and beyond the 1-7 checkpoint.
            if (x >= afterBridge.start.x) midbossBridge.gameObject.SetActive(!afterBridge.routeSection.midbossBridgeCollapsed);
            player.transform.position = player.Body.position = new Vector2(x, y);
            player.Body.linearVelocity = Vector2.zero;
            Physics2D.SyncTransforms();
            player.RefreshGrounded();
        }

        private void CheckReleased(Target target)
        {
            Assert.IsFalse(player.Mobility.IsTraveling);
            Assert.IsFalse(target.tether.enabled);
            Assert.IsTrue(player.Body.simulated && player.ControlsEnabled);
            Assert.AreEqual(gravity, player.Body.gravityScale, .001f);
        }

        private void Complete(Target target)
        {
            Assert.IsTrue(player.Mobility.IsGrappling && target.tether.enabled);
            var ring = target.tether.transform.parent.Find("Ring");
            var tip = target.tether.GetPosition(target.tether.positionCount - 1);
            Assert.Less(Vector3.Distance(tip, ring.position), .001f, "The tether must meet the displayed bud.");
            for (int i = 0; i < 120 && player.Mobility.IsTraveling; i++) player.Mobility.PhysicsTick();
            CheckReleased(target);
            Assert.AreEqual(target.point.destination.x, player.Body.position.x, .04f, "Stopped at " + player.Body.position);
            Assert.AreEqual(target.point.destination.y + sole + .065f, player.Body.position.y, .04f);
        }

        // Exercise real terrain sweeps, including the narrow chimney and all three aerial exits.
        [TestCase(43.224f, 42.2f, 5.72f)]
        [TestCase(77.406f, 79.1f, 4.65f)]
        [TestCase(94.557f, 91f, 4.65f)]
        [TestCase(97.162f, 93.627f, 9.98f)]
        [TestCase(119.964f, 118.7f, 13.24f)]
        [TestCase(124.615f, 119.28f, 20.265f)]
        [TestCase(161.625f, 160.1f, 10.72f)]
        [TestCase(161.625f, 161.7f, 12.59f)]
        [TestCase(160.54f, 160.54f, 19.6f)]
        [TestCase(167.016f, 161.075f, 23.08f)]
        [TestCase(179.953f, 182.162f, 14.913f)]
        [TestCase(182.162f, 182.162f, 11.62f)]
        [TestCase(182.162f, 183.85f, 9.6f)]
        [TestCase(227.896f, 223.8f, 4.7f)]
        [TestCase(294.13f, 290.5f, 7.15f)]
        [TestCase(312.047f, 310f, 7.1f)]
        public void AuthoredHookReachesExit(float hook, float x, float y)
        {
            StartAt(x, y);
            var target = At(hook);
            Assert.LessOrEqual(Vector2.Distance(player.Body.position, target.point.position), player.Data.player.grappleRange);
            Assert.IsTrue(player.Mobility.Begin(target.point, target.tether));
            Complete(target);
        }

        [UnityTest]
        public IEnumerator TapToDropAndCatchAgainWithoutAReboundOrExtraJump()
        {
            var key = keyboard[player.Data.player.boardAbilityKey];
            // In a UnityTest the fixture queues key events until the next input update.
            Press(key);
            InputSystem.Update();
            gravity = player.Body.gravityScale;
            Assert.AreEqual(Result.Started, player.TryMobilityInput(targets, true, true, out var first));
            Release(key);
            InputSystem.Update();
            for (int i = 0; i < 5; i++) player.Mobility.PhysicsTick();
            Vector2 drop = player.Body.position;
            Press(key);
            InputSystem.Update();
            Assert.IsTrue(player.Mobility.TryReleaseInput());
            // The campaign consumes V before PlayerActor2D's regular input scan on this frame.
            player.SendMessage("Update");
            Assert.IsFalse(player.IsAttacking, "Releasing V must not activate its equipped attack.");
            CheckReleased(first);
            Assert.AreEqual(drop, player.Body.position);
            Assert.IsFalse(player.Mobility.CanChainUp);
            Assert.AreEqual(Vector2.zero, player.Body.linearVelocity);
            Assert.AreEqual(Result.None, player.TryMobilityInput(targets, true, true, out _));
            Release(key);
            InputSystem.Update();
            yield return null;
            gravity = player.Body.gravityScale;
            Press(key);
            InputSystem.Update();
            Assert.AreEqual(Result.Started, player.TryMobilityInput(targets, true, true, out var second));
            Assert.AreSame(first, second);
            Complete(second);
        }

        [Test]
        public void ReleasingAHookNeverRestoresInputDuringParalysis()
        {
            var target = At(77.406f);
            Assert.IsTrue(player.Mobility.Begin(target.point, target.tether));
            player.Status.Apply("마비", .5f);
            player.Mobility.PhysicsTick();
            Assert.IsFalse(target.tether.enabled || player.Mobility.IsTraveling || player.ControlsEnabled);
            Assert.IsTrue(player.Body.simulated);
            Assert.AreEqual(gravity, player.Body.gravityScale, .001f);
            player.Status.Clear();
            Assert.IsTrue(player.ControlsEnabled);
        }

        [Test]
        public void SolidCeilingStopsThePullAndReturnsControlBelowTheRock()
        {
            StartAt(162.36f, 16.14f);
            var target = At(160.54f);
            Assert.IsTrue(player.Mobility.Begin(target.point, target.tether));
            for (int i = 0; i < 60 && player.Mobility.IsTraveling; i++) player.Mobility.PhysicsTick();
            CheckReleased(target);
            Assert.Less(player.Body.position.y + sole, 17.75f);
            Assert.IsTrue(player.Mobility.HookObstructed);
        }

        [Test]
        public void RepeatedAbilityInputDoesNotCancelAnUndergroundTransfer()
        {
            var tunnel = At(54.63f);
            StartAt(54.63f, 4.6f);
            Assert.IsTrue(player.Mobility.Begin(tunnel.point, tunnel.tether));
            Press(keyboard.vKey);
            Assert.IsFalse(player.Mobility.TryReleaseInput());
            Assert.IsTrue(player.Mobility.IsTraveling);
            Assert.IsFalse(player.Body.simulated);
            player.Mobility.EndBoardTravel(false);
            Assert.IsTrue(player.Body.simulated && player.ControlsEnabled);
        }

        [Test]
        public void PausedHookIgnoresReleaseAndJumpCarriesOnlyPartOfAscent()
        {
            var target = At(294.13f);
            StartAt(294.13f, 7.10f);
            Assert.IsTrue(player.Mobility.Begin(target.point, target.tether));
            player.Mobility.PhysicsTick();
            player.Mobility.SetTravelPaused(true);
            Press(keyboard.vKey);
            Assert.IsFalse(player.Mobility.TryReleaseInput());
            Release(keyboard.vKey);
            player.Mobility.SetTravelPaused(false);
            player.Mobility.PhysicsTick();
            Press(keyboard[player.Data.player.jumpKey]);
            Assert.IsTrue(player.Mobility.TryReleaseInput());
            CheckReleased(target);
            Assert.That(player.Body.linearVelocity.y, Is.GreaterThan(0).And.LessThan(player.Data.player.jumpForce));
        }

        [Test]
        public void ReleaseInNarrowPassageRestoresWidthAtLastOpenPosition()
        {
            StartAt(161.075f, 23.08f);
            var target = At(167.016f);
            var capsule = (CapsuleCollider2D)player.BodyCollider;
            var original = capsule.size;
            Assert.IsTrue(player.Mobility.Begin(target.point, target.tether));
            for (int i = 0; i < 100 && player.Mobility.IsTraveling && player.Body.position.y < 25.65f; i++)
                player.Mobility.PhysicsTick();
            Assert.Less(capsule.size.x, original.x);
            Press(keyboard.vKey);
            Assert.IsTrue(player.Mobility.TryReleaseInput());
            CheckReleased(target);
            Assert.AreEqual(original, capsule.size);
            Assert.Greater(player.Body.position.x, 166f);
        }

        [Test]
        public void HoldingVChainsOnlyAtTheAerialTransfer()
        {
            StartAt(182.162f, 11.62f);
            Press(keyboard.vKey);
            Assert.AreEqual(Result.Started, player.TryMobilityInput(targets, true, true, out var first));
            Assert.IsTrue(first.point.chainOnHold);
            Complete(first);
            InputSystem.Update();
            Assert.IsTrue(player.Mobility.CanChainUp);
            Assert.AreEqual(Result.Started, player.TryMobilityInput(targets, true, true, out var upper));
            Assert.AreSame(At(179.953f), upper);
            Complete(upper);
            Assert.IsFalse(player.Mobility.CanChainUp);
        }

        [TestCase(94.557f, 97.162f)]
        [TestCase(119.964f, 124.615f)]
        [TestCase(160.54f, 167.016f)]
        public void StandingOnAnExitPrefersTheNextHook(float current, float next)
        {
            var exit = At(current).point.destination;
            StartAt(exit.x, exit.y + .84f);
            Assert.IsTrue(player.IsGrounded);
            Assert.AreEqual(Result.Available, player.TryMobilityInput(targets, true, true, out var selected));
            Assert.AreSame(At(next), selected);
        }
    }
}
#endif
