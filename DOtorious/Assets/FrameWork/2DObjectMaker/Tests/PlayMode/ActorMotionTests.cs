#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace JYW.Game.ObjectMaker.Tests
{
    public sealed class ActorMotionTests : InputTestFixture
    {
        [TestCase("Idle")]
        [TestCase("Walk")]
        [TestCase("Run")]
        public void TheFirstPoseHasTheSameDurationAtTheLoopSeam(string state)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(
                $"Assets/Resources/Art/AcornPlayer/Animations/{state}.anim");
            var binding = EditorCurveBinding.PPtrCurve("", typeof(SpriteRenderer), "m_Sprite");
            var keys = AnimationUtility.GetObjectReferenceCurve(clip, binding);
            Assert.That(keys.Length, Is.GreaterThan(2));
            float step = keys[1].time - keys[0].time;
            for (int i = 1; i < keys.Length; ++i)
                Assert.That(keys[i].time - keys[i - 1].time, Is.EqualTo(step).Within(.0001f));
            float seam = keys[0].value == keys[^1].value ? 0f : step;
            var playback = AnimationUtility.GetAnimationClipSettings(clip);
            Assert.That(playback.stopTime - keys[^1].time, Is.EqualTo(seam).Within(.0001f),
                "An extra hold on the closing sprite stops the stride once every cycle.");
        }

        [Test]
        public void LandingRecoversInStagesWithoutLiftingTheSoles()
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Player/AcornPlayer.prefab");
            var profile = source.GetComponent<PlayerActor2D>().Data.player.motion;
            var clip = profile.landing;
            var renderer = Object.Instantiate(source.GetComponent<PlayerActor2D>().SpriteRenderer);
            var poses = new Dictionary<Sprite, (float center, float sole)>();
            try
            {
                // PlayerMotionPlayback maps the authored landing duration onto the whole
                // sprite curve. Unity includes a final sample's hold in AnimationClip.length.
                Assert.That(profile.landingSeconds, Is.EqualTo(.13f).Within(.001f));
                foreach (var hz in new[] { 30, 45, 50, 60, 72, 75, 90, 100, 120, 144, 165, 180 })
                {
                    float start = 0, last = 0, foot = 0, peakStep = 0;
                    for (int i = 0; i < Mathf.CeilToInt(profile.landingSeconds * hz); ++i)
                    {
                        clip.SampleAnimation(renderer.gameObject, (float)i / hz / profile.landingSeconds * clip.length);
                        var sprite = renderer.sprite;
                        Assert.IsNotNull(sprite);
                        if (!poses.TryGetValue(sprite, out var pose))
                        {
                            var rect = sprite.rect;
                            int count = 0, bottom = (int)rect.height;
                            float sum = 0;
                            for (int x = 0; x < rect.width; x += 2)
                            for (int y = 0; y < rect.height; y++)
                            {
                                if (sprite.texture.GetPixel((int)rect.x + x, (int)rect.y + y).a < .5f) continue;
                                sum += y + .5f; bottom = Mathf.Min(bottom, y); count++;
                            }
                            Assert.Greater(count, 0);
                            pose = (sum / count - sprite.pivot.y, bottom - sprite.pivot.y);
                            poses.Add(sprite, pose);
                        }
                        if (i == 0) { start = last = pose.center; foot = pose.sole; }
                        Assert.That(pose.sole, Is.EqualTo(foot).Within(1.1f), sprite.name);
                        peakStep = Mathf.Max(peakStep, Mathf.Abs(pose.center - last));
                        last = pose.center;
                    }
                    Assert.Greater(last - start, 20f, "Keep the full landing crouch.");
                    Assert.Less(peakStep, (last - start) * .6f, $"Single-frame rise at {hz} Hz");
                }
            }
            finally { Object.DestroyImmediate(renderer.gameObject); }
        }

        [UnityTest]
        public IEnumerator BothPlayablePrefabsAdvanceBetweenPhysicsSteps()
        {
            var prior = Time.captureDeltaTime;
            var priorScale = Time.timeScale;
            var lane = new GameObject("Motion lane") { layer = 15 };
            try
            {
                Time.captureDeltaTime = 1f / 120;
                Time.timeScale = 1;
                var floor = lane.AddComponent<BoxCollider2D>();
                floor.offset = Vector2.down * .5f;
                floor.size = new Vector2(100f, 1f);
                var intro = Spawn("OpeningDot", new Vector2(-25f, 0f), lane.transform);
                var player = Spawn("AcornPlayer", new Vector2(20f, .84f), lane.transform);
                var visual = intro.transform.Find("IntroDotVisual");
                visual.gameObject.SetActive(true);
                intro.ConfigureOpening(new PlayerActor2D.OpeningSettings { route = lane.transform, visual = visual }, null, null);
                intro.Opening.IntroMoveAllowed = intro.Opening.IntroDashAllowed = true;
                Physics2D.SyncTransforms();
                var keyboard = InputSystem.AddDevice<Keyboard>();
                keyboard.MakeCurrent();
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.RightArrow));
                foreach (bool sprint in new[] { false, true })
                {
                    if (sprint)
                    {
                        // The opening distinguishes a tap from a hold in wall-clock time even
                        // when a batch runner captures a second of simulated time in milliseconds.
                        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftShift));
                        yield return new WaitForSecondsRealtime(intro.Data.player.combat.sprintHold + .05f);
                        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.RightArrow, Key.LeftShift));
                    }
                    yield return new WaitForSeconds(.36f);
                    var a = intro.transform.position.x;
                    var b = player.transform.position.x;
                    for (int frame = 0; frame < 72; ++frame)
                    {
                        yield return null;
                        CheckStep(intro, sprint, ref a);
                        CheckStep(player, sprint, ref b);
                    }
                }
            }
            finally
            {
                Time.timeScale = priorScale;
                Time.captureDeltaTime = prior;
                Object.DestroyImmediate(lane);
            }
        }

        [UnityTest]
        public IEnumerator LandingStartsANewStrideInsteadOfPlayingTwoContacts()
        {
            var prior = Time.captureDeltaTime;
            var priorScale = Time.timeScale;
            var lane = new GameObject("Landing lane") { layer = 15 };
            try
            {
                Time.captureDeltaTime = 1f / 60f;
                Time.timeScale = 1;
                var floor = lane.AddComponent<BoxCollider2D>();
                floor.offset = Vector2.down * .5f;
                floor.size = new Vector2(32f, 1f);
                var actor = Spawn("AcornPlayer", new Vector2(2f, .84f), lane.transform);
                Physics2D.SyncTransforms();
                yield return new WaitForSeconds(.3f);
                Assert.IsTrue(actor.IsGrounded);
                var contacts = new List<string>();
                var steps = new PlayerActor2D.FootstepMotor(actor, (key, _) => contacts.Add(key))
                    { WalkStride = 1f, RunStride = 1f };
                steps.Tick();
                actor.Body.position += Vector2.right * .9f;
                steps.Tick();
                Assert.IsTrue(actor.TryJump());
                for (int i = 0; i < 160 && contacts.Count == 0; ++i)
                {
                    yield return null;
                    steps.Tick();
                }
                CollectionAssert.AreEqual(new[] { "Player.Land" }, contacts);
                actor.Body.position += Vector2.right * .21f;
                steps.Tick();
                Assert.AreEqual(1, contacts.Count, "Landing and the first short movement cannot be two footfalls.");
                actor.Body.position += Vector2.right * .84f;
                steps.Tick();
                CollectionAssert.AreEqual(new[] { "Player.Land", "Foot.1.Left" }, contacts);
            }
            finally
            {
                Time.timeScale = priorScale;
                Time.captureDeltaTime = prior;
                Object.DestroyImmediate(lane);
            }
        }

        private static PlayerActor2D Spawn(string name, Vector2 position, Transform root)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Player/{name}.prefab");
            return Object.Instantiate(source, position, Quaternion.identity, root).GetComponent<PlayerActor2D>();
        }

        private static void CheckStep(PlayerActor2D actor, bool sprint, ref float previous)
        {
            float speed = actor.Data.core.moveSpeed * (sprint ? actor.Data.player.runSpeedMultiplier : 1);
            float x = actor.transform.position.x;
            Assert.That(x - previous, Is.EqualTo(speed * Time.deltaTime).Within(.002f),
                $"{actor.name} moved unevenly, sprint {sprint}");
            previous = x;
        }
    }
}
#endif
