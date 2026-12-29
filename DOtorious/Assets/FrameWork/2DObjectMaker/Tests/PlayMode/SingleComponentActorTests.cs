using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;

namespace JYW.Game.ObjectMaker.Tests
{
    public sealed class SingleComponentActorTests : InputTestFixture
    {
        private readonly List<Object> cleanup = new List<Object>();
        private Keyboard keys;
        [SetUp] public void SetUpWorld()
        {
            Time.timeScale=1;
            keys=InputSystem.AddDevice<Keyboard>(); keys.MakeCurrent();
        }
        [TearDown] public void RemoveWorld()
        {
            for (int i=cleanup.Count-1;i>=0;i--) if(cleanup[i]) Object.DestroyImmediate(cleanup[i]);
            cleanup.Clear(); Time.timeScale=1;
        }
        private ObjectDefinitionData Data(ObjectKind kind)
        {
            var data=ObjectDefinitionData.CreateSG001();data.kind=kind;
            data.core.maxHealth=20;data.core.defense=0;data.core.moveSpeed=4;
            data.hit.blinkSeconds=0;data.hit.hitStopSeconds=0;
            data.player.moveLeftKey=Key.LeftArrow;data.player.moveRightKey=Key.RightArrow;
            data.player.jumpKey=Key.C;data.player.runKey=Key.LeftShift;
            data.player.groundMask=1<<15;data.player.gravityScale=1;
            data.player.attacks=new List<ObjectPlayerAttack> { new ObjectPlayerAttack {
                key=Key.Z,pattern=ObjectPlayerAttackPattern.Melee,damage=2,
                inputDelaySeconds=.02f,activeSeconds=.12f,recoverySeconds=.08f,cooldownSeconds=.15f,
                range=1.5f,hitboxHeight=1.2f,knockback=0,targetInvulnerabilitySeconds=0 }};
            return data;
        }
        private T Actor<T>(ObjectDefinitionData data,Vector2 position,bool physics=false) where T:ObjectActor2D
        {
            var go=new GameObject(typeof(T).Name); cleanup.Add(go);go.transform.position=position;
            var body=go.AddComponent<Rigidbody2D>();body.bodyType=physics?RigidbodyType2D.Dynamic:RigidbodyType2D.Kinematic;
            body.gravityScale=physics?1:0;body.freezeRotation=true;
            var collider=go.AddComponent<BoxCollider2D>();collider.size=Vector2.one;
            var actor=go.AddComponent<T>();actor.Configure(null,body,collider,go.transform,null,null);actor.SetPrefabData(data);
            return actor;
        }
        private void Floor()
        {
            var go=new GameObject("Ground");cleanup.Add(go);go.layer=15;go.transform.position=new Vector2(0,-.5f);
            go.AddComponent<BoxCollider2D>().size=new Vector2(40,1);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ARealHitAllowsASkillLinkButAWhiffKeepsItsRecovery(bool connects)
        {
            var lane = new Vector2(4800, 2000);
            var data = Data(ObjectKind.Player);
            var punch = data.player.attacks[0];
            punch.inputDelaySeconds = 0;
            var skill = punch.Clone();
            skill.key = Key.B;
            data.player.attacks.Add(skill);
            var hero = Actor<PlayerActor2D>(data, lane);
            var target = Actor<EnemyActor2D>(Data(ObjectKind.Monster), lane + Vector2.right * (connects ? 1 : 6));
            target.BrainEnabled = false;
            hero.SetFacing(1);
            Physics2D.SyncTransforms();
            Assert.IsTrue(hero.TryStartAttack(0));
            Assert.AreEqual(connects, hero.Combat.CanFollowUp);
            Assert.AreEqual(connects, hero.TryStartAttack(1));
            Assert.AreEqual(connects ? 1 : 0, hero.CurrentAttackIndex);
            Assert.AreEqual(connects ? 15 : 20, target.CurrentHealth, "The linked skill adds one point.");
            Assert.AreEqual(connects, hero.GetAttackCooldownRemaining(0) > 0);
        }

        [UnityTest]
        public IEnumerator BufferedSkillWaitsForImpactThenCutsRecovery()
        {
            var lane = new Vector2(4820, 2000);
            var data = Data(ObjectKind.Player);
            var punch = data.player.attacks[0];
            punch.inputDelaySeconds = .09f;
            punch.recoverySeconds = .65f;
            data.player.combat.inputBuffer = .2f;
            var skill = punch.Clone();
            skill.inputDelaySeconds = 0;
            skill.key = Key.B;
            data.player.attacks.Add(skill);
            var hero = Actor<PlayerActor2D>(data, lane);
            var target = Actor<EnemyActor2D>(Data(ObjectKind.Monster), lane + Vector2.right);
            target.BrainEnabled = false;
            hero.SetFacing(1);
            Physics2D.SyncTransforms();
            Assert.IsTrue(hero.TryStartAttack(0));
            Press(keys.bKey);
            InputSystem.Update();
            hero.SendMessage("Update");
            Assert.AreEqual(0, hero.CurrentAttackIndex);
            Release(keys.bKey);
            yield return new WaitForSeconds(.20f);
            Assert.AreEqual(1, hero.CurrentAttackIndex);
            Assert.AreEqual(15, target.CurrentHealth);
        }

        [UnityTest]
        public IEnumerator LinkedPointBlankThrowWaitsForThePunchProtectionToEnd()
        {
            var lane = new Vector2(4860, 2000);
            var data = Data(ObjectKind.Player);
            data.player.attacks[0].inputDelaySeconds = 0;
            data.player.attacks[0].targetInvulnerabilitySeconds = .075f;
            data.player.attacks.Add(new ObjectPlayerAttack
            {
                key = Key.X, pattern = ObjectPlayerAttackPattern.Projectile, damage = 2,
                inputDelaySeconds = .05f, activeSeconds = .095f, recoverySeconds = .075f,
                projectileSpeed = 18f, projectileLifetime = .4f, projectileRadius = .12f
            });
            var hero = Actor<PlayerActor2D>(data, lane);
            var foe = Actor<EnemyActor2D>(Data(ObjectKind.Monster), lane + Vector2.right * 1.2f);
            foe.BrainEnabled = false;
            Physics2D.SyncTransforms();
            hero.SetFacing(1);
            Assert.IsTrue(hero.TryStartAttack(0));
            Assert.IsTrue(hero.TryStartAttack(1));
            Assert.AreEqual(18, foe.CurrentHealth);
            yield return new WaitForSeconds(.25f);
            Assert.AreEqual(15, foe.CurrentHealth);
        }

        [UnityTest]
        public IEnumerator AThrowFromInsideABossPushesAwayOnEitherSide()
        {
            foreach (int side in new[] { -1, 1 })
            {
                var lane = new Vector2(4720 + side * 10, 2000);
                var data = Data(ObjectKind.Player);
                data.player.attacks.Add(new ObjectPlayerAttack
                {
                    key = Key.X, pattern = ObjectPlayerAttackPattern.Projectile, damage = 2,
                    inputDelaySeconds = .05f, activeSeconds = .095f, recoverySeconds = .075f,
                    projectileSpeed = 11f, projectileLifetime = .4f, projectileRadius = .18f, knockback = .2f
                });
                var hero = Actor<PlayerActor2D>(data, lane);
                var machine = Data(ObjectKind.Monster);
                machine.objectId = "Machine";
                var boss = Actor<EnemyActor2D>(machine, lane + Vector2.right * (.16f * side));
                boss.EnableCampaignCombat();
                boss.BrainEnabled = false;
                hero.SetFacing(side);
                Physics2D.SyncTransforms();
                Assert.IsTrue(hero.TryStartAttack(1));
                yield return new WaitForSeconds(.19f);
                Assert.AreEqual(18, boss.CurrentHealth);
                Assert.That((boss.Body.position.x - lane.x) * side, Is.EqualTo(.36f).Within(.01f));
                Assert.AreEqual(lane, hero.Body.position);
            }
        }

        [UnityTest]
        public IEnumerator BufferedThrowAfterAHammerHitConnectsWithoutAnExtraPunchBonus()
        {
            float prior = Time.captureDeltaTime;
            try
            {
                foreach (int fps in new[] { 30, 60, 120 })
                {
                    Time.captureDeltaTime = 1f / fps;
                    yield return null;
                    var lane = new Vector2(4880 + fps, 2000);
                    var data = Data(ObjectKind.Player);
                    data.player.combat.inputBuffer = .135f;
                    var hammer = data.player.attacks[0].Clone();
                    hammer.key = Key.V;
                    hammer.damage = 3;
                    hammer.inputDelaySeconds = .09f;
                    hammer.targetInvulnerabilitySeconds = .10f;
                    data.player.attacks.Add(hammer);
                    data.player.attacks.Add(new ObjectPlayerAttack
                    {
                        key = Key.X, pattern = ObjectPlayerAttackPattern.Projectile, damage = 2,
                        inputDelaySeconds = .05f, activeSeconds = .095f, recoverySeconds = .075f,
                        projectileSpeed = 11, projectileLifetime = .4f, projectileRadius = .12f
                    });
                    var hero = Actor<PlayerActor2D>(data, lane);
                    var foe = Actor<EnemyActor2D>(Data(ObjectKind.Monster), lane + Vector2.right * 1.2f);
                    foe.BrainEnabled = false;
                    hero.SetFacing(1);
                    Physics2D.SyncTransforms();
                    Assert.IsTrue(hero.TryStartAttack(1));
                    Press(keys.xKey);
                    InputSystem.Update();
                    hero.SendMessage("Update");
                    Release(keys.xKey);
                    yield return new WaitForSeconds(.34f);
                    Assert.AreEqual(15, foe.CurrentHealth, fps + " FPS, hammer and one unboosted throw");
                }
            }
            finally { Time.captureDeltaTime = prior; }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TapRollCancelsOnlyAConfirmedSwing(bool connects)
        {
            var data = Data(ObjectKind.Player);
            data.player.combat.sprintHold = .4f;
            data.player.attacks[0].inputDelaySeconds = 0;
            data.player.attacks.Add(new ObjectPlayerAttack
            {
                key = Key.LeftShift, pattern = ObjectPlayerAttackPattern.Dash, damage = 0,
                inputDelaySeconds = 0, activeSeconds = .17f, recoverySeconds = .06f, dashSpeed = 10f
            });
            var lane = new Vector2(4880, 2000);
            var hero = Actor<PlayerActor2D>(data, lane);
            var foe = Actor<EnemyActor2D>(Data(ObjectKind.Monster), lane + Vector2.right * (connects ? 1 : 7));
            foe.BrainEnabled = false;
            Physics2D.SyncTransforms();
            hero.SetFacing(1);
            Assert.IsTrue(hero.TryStartAttack(0));
            Press(keys.leftShiftKey);
            hero.SendMessage("Update");
            Release(keys.leftShiftKey);
            hero.SendMessage("Update");
            Assert.AreEqual(connects, hero.Combat.IsDodging);
        }

        [UnityTest]
        public IEnumerator RollReleaseAndAttackInTheSameFrameCanCounterOnlyARealHit()
        {
            var data = Data(ObjectKind.Player);
            data.player.combat.inputBuffer = .135f;
            data.player.combat.dodgeProtection = .13f;
            data.player.attacks.Add(new ObjectPlayerAttack
            {
                key = Key.LeftShift, pattern = ObjectPlayerAttackPattern.Dash, damage = 0,
                inputDelaySeconds = 0, activeSeconds = .14f, recoverySeconds = .04f, dashSpeed = 1f
            });
            var lane = new Vector2(4840, 2000);
            var hero = Actor<PlayerActor2D>(data, lane);
            var foe = Actor<EnemyActor2D>(Data(ObjectKind.Monster), lane + Vector2.left);
            foe.BrainEnabled = false;
            hero.SetFacing(1);
            Physics2D.SyncTransforms();
            var attacks = new List<ObjectCombatMove>();
            hero.StrikeStarted += (index, step, move) => { if (index == 0) attacks.Add(move); };
            Press(keys.rightShiftKey);
            hero.SendMessage("Update");
            InputSystem.QueueStateEvent(keys, new UnityEngine.InputSystem.LowLevel.KeyboardState(Key.Z));
            InputSystem.Update();
            hero.SendMessage("Update");
            Assert.IsTrue(hero.Combat.IsDodging, "A fresh jab must not consume the short release.");
            Assert.IsFalse(hero.Combat.CounterReady);
            Assert.IsFalse(hero.TryReceiveDamage(new ObjectDamageRequest(3, foe.gameObject, foe.Body.position,
                .1f, 0, ObjectDamageCause.Attack)));
            Assert.IsTrue(hero.Combat.CounterReady);
            Assert.IsTrue(hero.Combat.IsDodging, "The early roll must finish before the buffered counter.");
            Release(keys.zKey);
            yield return new WaitForSeconds(.18f);
            CollectionAssert.AreEqual(new[] { ObjectCombatMove.Counter }, attacks);
            Assert.IsFalse(hero.Combat.CounterReady);
            Assert.AreEqual(20, hero.CurrentHealth);
            Assert.AreEqual(15, foe.CurrentHealth);
        }

        [UnityTest]
        public IEnumerator ShiftTapWithNoIncomingHitNeverInventsACounterOrBlocksAnAttackOnCooldown()
        {
            var data = Data(ObjectKind.Player);
            data.player.combat.inputBuffer = .135f;
            data.player.attacks.Add(new ObjectPlayerAttack
            {
                key = Key.LeftShift, pattern = ObjectPlayerAttackPattern.Dash, damage = 0,
                inputDelaySeconds = 0, activeSeconds = .14f, recoverySeconds = .04f, cooldownSeconds = .46f
            });
            var hero = Actor<PlayerActor2D>(data, new Vector2(4840, 2000));
            for (int tap = 0; tap < 2; ++tap)
            {
                Press(keys.leftShiftKey);
                hero.SendMessage("Update");
                InputSystem.QueueStateEvent(keys, new UnityEngine.InputSystem.LowLevel.KeyboardState(Key.Z));
                InputSystem.Update();
                hero.SendMessage("Update");
                Release(keys.zKey);
                Assert.IsFalse(hero.Combat.CounterReady);
                if (tap == 0)
                {
                    Assert.IsTrue(hero.Combat.IsDodging);
                    yield return new WaitForSeconds(.24f);
                    Assert.IsFalse(hero.IsAttacking, "No stray swing after the missed dodge.");
                    Assert.Greater(hero.GetAttackCooldownRemaining(1), .14f);
                }
                else
                {
                    Assert.AreEqual(0, hero.CurrentAttackIndex);
                    Assert.AreEqual(ObjectCombatMove.Normal, hero.Combat.CurrentMove);
                }
            }
        }

        [UnityTest]
        public IEnumerator BufferedJumpWaitsForPhysicsAndFollowsTheLiftedCampaignGuard()
        {
            Floor();
            var data = Data(ObjectKind.Player);
            data.player.jumpForce = 8.9f;
            data.player.combat.inputBuffer = .135f;
            var hero = Actor<PlayerActor2D>(data, new Vector2(0, .51f), true);
            var guardData = Data(ObjectKind.Monster);
            guardData.objectId = "Driom";
            guardData.role = "Guard";
            var guard = Actor<EnemyActor2D>(guardData, new Vector2(1.3f, .51f), true);
            guard.EnableCampaignCombat();
            guard.BrainEnabled = false;
            hero.SetFacing(1);
            Physics2D.SyncTransforms();
            Assert.IsTrue(hero.RefreshGrounded());
            InputSystem.QueueStateEvent(keys, new UnityEngine.InputSystem.LowLevel.KeyboardState(Key.UpArrow, Key.Z, Key.C));
            InputSystem.Update();
            hero.SendMessage("Update");
            InputSystem.QueueStateEvent(keys, new UnityEngine.InputSystem.LowLevel.KeyboardState());
            InputSystem.Update();
            yield return new WaitForSeconds(.14f);
            Assert.Greater(guard.Body.position.y, .6f);
            Assert.IsTrue(hero.Combat.IsChasing, "The buffered C must survive until the first physical rise.");
            Assert.IsFalse(hero.Combat.ChaseReady);
            Assert.Greater(hero.Body.linearVelocity.y, 0);
            Assert.IsFalse(hero.TryJump());
            Assert.IsTrue(hero.TryStartAttack(0, ObjectCombatMove.AirStrike));
        }

        [UnityTest]
        public IEnumerator AGuardPinnedToTheFloorCannotOfferAnAerialChase()
        {
            Floor();
            var hero = Actor<PlayerActor2D>(Data(ObjectKind.Player), new Vector2(0, .51f), true);
            var data = Data(ObjectKind.Monster);
            data.objectId = "Driom";
            data.role = "Guard";
            var guard = Actor<EnemyActor2D>(data, new Vector2(1.2f, .51f), true);
            guard.EnableCampaignCombat();
            guard.BrainEnabled = false;
            guard.Body.constraints |= RigidbodyConstraints2D.FreezePositionY;
            hero.SetFacing(1);
            Physics2D.SyncTransforms();
            Assert.IsTrue(hero.RefreshGrounded());
            Assert.IsTrue(hero.TryStartAttack(0, ObjectCombatMove.Launcher));
            yield return new WaitForSeconds(.13f);
            Assert.Less(guard.CurrentHealth, 20);
            Assert.IsFalse(hero.Combat.ChaseReady);
            Assert.IsTrue(hero.Combat.CanFollowUp);
        }

        [UnityTest]
        public IEnumerator AChaseRequiresActualLiftAndEndsWhenTheTargetDrops()
        {
            Floor();
            var hero = Actor<PlayerActor2D>(Data(ObjectKind.Player), new Vector2(0, .51f), true);
            var bossData = Data(ObjectKind.Monster);
            bossData.objectId = "Machine";
            var boss = Actor<EnemyActor2D>(bossData, new Vector2(1.2f, .51f));
            boss.EnableCampaignCombat();
            boss.BrainEnabled = false;
            hero.SetFacing(1);
            Physics2D.SyncTransforms();
            Assert.IsTrue(hero.RefreshGrounded());
            Assert.IsTrue(hero.TryStartAttack(0, ObjectCombatMove.Launcher));
            yield return new WaitForSeconds(.11f);
            Assert.Less(boss.CurrentHealth, 20);
            Assert.IsFalse(hero.Combat.ChaseReady, "The machine cannot be launched.");
            Assert.Zero(hero.Combat.ChaseRemainingFraction);
            Assert.IsTrue(hero.Combat.CanFollowUp, "The hit still counts for ordinary skill links.");
            yield return new WaitForSeconds(.55f);
            var guardData = Data(ObjectKind.Monster);
            guardData.objectId = "Driom";
            guardData.role = "Guard";
            var guard = Actor<EnemyActor2D>(guardData, new Vector2(1.5f, .51f), true);
            guard.EnableCampaignCombat();
            guard.BrainEnabled = false;
            Physics2D.IgnoreCollision(guard.BodyCollider, boss.BodyCollider);
            Physics2D.SyncTransforms();
            Assert.IsTrue(hero.TryStartAttack(0, ObjectCombatMove.Launcher));
            yield return new WaitForSeconds(.14f);
            Assert.Greater(guard.Body.position.y, .6f);
            Assert.IsTrue(hero.Combat.ChaseReady, "An immune target must not mask a lifted guard.");
            guard.ForceDeath();
            Assert.IsFalse(hero.Combat.ChaseReady);
            Assert.Zero(hero.Combat.ChaseRemainingFraction);
        }

        [UnityTest]
        public IEnumerator BufferedJumpChasesTheUppercutAndAllowsAnImmediateAirStrike()
        {
            Floor();
            var data = Data(ObjectKind.Player);
            data.player.combat.inputBuffer = .2f;
            data.player.jumpForce = 8.9f;
            var hero = Actor<PlayerActor2D>(data, new Vector2(0, .51f), true);
            var target = Actor<EnemyActor2D>(Data(ObjectKind.Monster), new Vector2(1.3f, .51f));
            target.BrainEnabled = false;
            hero.SetFacing(1);
            Physics2D.SyncTransforms();
            Assert.IsTrue(hero.RefreshGrounded());
            var moves = new List<ObjectCombatMove>();
            target.Damaged += hit => moves.Add(hit.Request.Move);
            InputSystem.QueueStateEvent(keys, new UnityEngine.InputSystem.LowLevel.KeyboardState(Key.UpArrow, Key.Z, Key.C));
            InputSystem.Update();
            hero.SendMessage("Update");
            Assert.AreEqual(ObjectCombatMove.Launcher, hero.Combat.CurrentMove);
            InputSystem.QueueStateEvent(keys, new UnityEngine.InputSystem.LowLevel.KeyboardState());
            InputSystem.Update();
            yield return new WaitForSeconds(.13f);
            CollectionAssert.AreEqual(new[] { ObjectCombatMove.Launcher }, moves);
            Assert.Greater(hero.Body.linearVelocity.y, 0);
            Assert.IsFalse(hero.IsGrounded);
            Assert.IsFalse(hero.TryJump(), "Chasing should only use the ordinary grounded jump.");
            Assert.IsTrue(hero.TryStartAttack(0, ObjectCombatMove.AirStrike));
        }

        [UnityTest]
        public IEnumerator OneJumpChasesTheSameTargetUnderALowPlatform()
        {
            Floor();
            var beam = new GameObject("Low deck") { layer = 15 };
            cleanup.Add(beam);
            beam.transform.position = new Vector2(0, 1.4f);
            var ceiling = beam.AddComponent<BoxCollider2D>();
            ceiling.size = new Vector2(40f, .2f);
            var priorStep = Time.captureDeltaTime;
            var priorRate = Time.timeScale;
            try
            {
                int lane = -15;
                foreach (int fps in new[] { 30, 60, 120 })
                foreach (float rate in new[] { 1f, .5f })
                {
                    Time.captureDeltaTime = 1f / fps;
                    Time.timeScale = rate;
                    yield return null;
                    yield return CheckLowDeck(lane, ceiling, fps + " FPS, rate " + rate);
                    lane += 5;
                }
            }
            finally
            {
                Time.captureDeltaTime = priorStep;
                Time.timeScale = priorRate;
            }
        }

        private IEnumerator CheckLowDeck(float x, BoxCollider2D ceiling, string sample)
        {
            var data = Data(ObjectKind.Player);
            data.player.jumpForce = 8.9f;
            data.player.gravityScale = 1.42f;
            data.player.combat.inputBuffer = .135f;
            var basic = data.player.attacks[0];
            basic.activeSeconds = .075f;
            basic.recoverySeconds = .105f;
            basic.cooldownSeconds = .09f;
            basic.targetInvulnerabilitySeconds = .075f;
            var hero = Actor<PlayerActor2D>(data, new Vector2(x, .51f), true);
            var target = Actor<EnemyActor2D>(Data(ObjectKind.Monster), new Vector2(x + 1.3f, .51f));
            target.BrainEnabled = false;
            hero.SetFacing(1);
            Physics2D.SyncTransforms();
            Assert.IsTrue(hero.RefreshGrounded(), sample);
            var sequence = new List<ObjectCombatMove>();
            target.Damaged += hit => sequence.Add(hit.Request.Move);
            void Tap(params Key[] command)
            {
                InputSystem.QueueStateEvent(keys, new UnityEngine.InputSystem.LowLevel.KeyboardState(command));
                InputSystem.Update();
                hero.SendMessage("Update");
                InputSystem.QueueStateEvent(keys, new UnityEngine.InputSystem.LowLevel.KeyboardState());
                InputSystem.Update();
            }
            Tap(Key.UpArrow, Key.Z);
            yield return new WaitForSeconds(.10f);
            Assert.IsTrue(hero.Combat.ChaseReady, sample);
            Assert.That(hero.Combat.ChaseRemainingFraction, Is.InRange(.5f, 1f), sample);
            Tap(Key.C);
            yield return new WaitForSeconds(.22f);
            Assert.Zero(hero.Combat.ChaseRemainingFraction, sample);
            Assert.IsFalse(hero.IsGrounded, sample + " low deck consumed the aerial follow-up.");
            Assert.LessOrEqual(hero.BodyCollider.bounds.max.y, ceiling.bounds.min.y + .02f, sample);
            Tap(Key.Z);
            yield return new WaitForSeconds(.20f);
            Tap(Key.DownArrow, Key.Z);
            yield return new WaitForSeconds(.27f);
            Assert.IsTrue(hero.IsGrounded, sample);
            CollectionAssert.AreEqual(new[] { ObjectCombatMove.Launcher, ObjectCombatMove.AirStrike, ObjectCombatMove.Plunge }, sequence, sample);
            Assert.AreEqual(10, target.CurrentHealth, sample + " expected 3 + 3 + 4 damage.");
            hero.gameObject.SetActive(false);
            target.gameObject.SetActive(false);
            TestContext.WriteLine("Low-deck pursuit passed at " + sample);
        }

        [UnityTest]
        public IEnumerator AirPlungeHitsEachTargetOnlyOnceAndReachesBothSidesOnLanding()
        {
            Floor();
            var hero = Actor<PlayerActor2D>(Data(ObjectKind.Player), new Vector2(0, 3.5f), true);
            var direct = Actor<EnemyActor2D>(Data(ObjectKind.Monster), new Vector2(.35f, .51f));
            var rear = Actor<EnemyActor2D>(Data(ObjectKind.Monster), new Vector2(-1.8f, .51f));
            direct.BrainEnabled = rear.BrainEnabled = false;
            hero.SetFacing(1);
            Physics2D.SyncTransforms();
            Assert.IsFalse(hero.RefreshGrounded());
            int waves = 0;
            hero.StrikeStarted += (_, _, move) => { if (move == ObjectCombatMove.Plunge) ++waves; };
            InputSystem.QueueStateEvent(keys, new UnityEngine.InputSystem.LowLevel.KeyboardState(Key.DownArrow, Key.Z));
            InputSystem.Update();
            hero.SendMessage("Update");
            Assert.IsTrue(hero.Combat.IsPlunging);
            Assert.Less(hero.Body.linearVelocity.y, -10);
            InputSystem.QueueStateEvent(keys, new UnityEngine.InputSystem.LowLevel.KeyboardState());
            InputSystem.Update();
            yield return new WaitForSeconds(.40f);
            Assert.IsTrue(hero.IsGrounded);
            Assert.IsFalse(hero.Combat.IsPlunging);
            Assert.AreEqual(1, waves);
            Assert.AreEqual(16, direct.CurrentHealth);
            Assert.AreEqual(16, rear.CurrentHealth);
        }

        [UnityTest]
        public IEnumerator CounterCommitsAfterTheAttackerCrossesDuringWindup()
        {
            var data = Data(ObjectKind.Player);
            data.player.combat.dodgeProtection = .13f;
            data.player.attacks.Add(new ObjectPlayerAttack
            {
                key = Key.LeftShift, pattern = ObjectPlayerAttackPattern.Dash, damage = 0,
                inputDelaySeconds = 0, activeSeconds = .17f, recoverySeconds = .06f, dashSpeed = 1f
            });
            var lane = new Vector2(4840, 2000);
            var hero = Actor<PlayerActor2D>(data, lane);
            var foe = Actor<EnemyActor2D>(Data(ObjectKind.Monster), lane + Vector2.left);
            foe.BrainEnabled = false;
            Physics2D.SyncTransforms();
            Press(keys.leftShiftKey);
            InputSystem.Update();
            hero.SendMessage("Update");
            Release(keys.leftShiftKey);
            InputSystem.Update();
            hero.SendMessage("Update");
            Assert.IsTrue(hero.Combat.IsDodging);
            Assert.IsFalse(hero.TryReceiveDamage(new ObjectDamageRequest(3, foe.gameObject,
                foe.Body.position, .1f, 0, ObjectDamageCause.Attack)));
            yield return new WaitForSeconds(.085f);
            Assert.IsTrue(hero.TryStartAttack(0, ObjectCombatMove.Counter));
            Assert.IsFalse(hero.IsFacingRight);
            foe.transform.position = foe.Body.position = hero.Body.position + Vector2.right * .33f;
            Physics2D.SyncTransforms();
            yield return new WaitForSeconds(.09f);
            Assert.IsTrue(hero.IsFacingRight);
            Assert.AreEqual(15, foe.CurrentHealth);
        }

        [UnityTest]
        public IEnumerator TimedRollEarnsOneCounterAndTurnsBackToTheAttacker()
        {
            var data = Data(ObjectKind.Player);
            data.player.combat.dodgeProtection = .13f;
            data.player.attacks.Add(new ObjectPlayerAttack
            {
                key = Key.LeftShift, pattern = ObjectPlayerAttackPattern.Dash, damage = 0,
                inputDelaySeconds = 0, activeSeconds = .17f, recoverySeconds = .06f, dashSpeed = 1f
            });
            var lane = new Vector2(4840, 2000);
            var hero = Actor<PlayerActor2D>(data, lane);
            var foe = Actor<EnemyActor2D>(Data(ObjectKind.Monster), lane + Vector2.left);
            foe.BrainEnabled = false;
            hero.SetFacing(1);
            Physics2D.SyncTransforms();
            int dodges = 0;
            hero.PerfectDodged += () => ++dodges;
            Press(keys.leftShiftKey);
            InputSystem.Update();
            hero.SendMessage("Update");
            Release(keys.leftShiftKey);
            InputSystem.Update();
            hero.SendMessage("Update");
            Assert.IsTrue(hero.Combat.IsDodging);
            Assert.IsFalse(hero.Combat.CounterReady);
            var incoming = new ObjectDamageRequest(3, foe.gameObject, foe.Body.position, .1f, 0, ObjectDamageCause.Attack);
            Assert.IsFalse(hero.TryReceiveDamage(incoming));
            Assert.IsFalse(hero.TryReceiveDamage(incoming));
            Assert.AreEqual(1, dodges);
            Assert.IsTrue(hero.Combat.CounterReady);
            yield return new WaitForSeconds(.1f);
            Press(keys.zKey);
            yield return null;
            Release(keys.zKey);
            yield return new WaitForSeconds(.07f);
            Assert.IsFalse(hero.Combat.CounterReady);
            Assert.IsFalse(hero.IsFacingRight);
            Assert.AreEqual(15, foe.CurrentHealth);
            Assert.AreEqual(20, hero.CurrentHealth);
            Assert.AreEqual(data.core.defense, hero.Data.core.defense);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LeavingTheLedgeAllowsOneJumpUnlessControlsWereTakenAway(bool interrupt)
        {
            Floor();
            var support = (GameObject)cleanup[0];
            var hero = Actor<PlayerActor2D>(Data(ObjectKind.Player), new Vector2(0, .51f), true);
            Physics2D.SyncTransforms();
            Assert.That(hero.RefreshGrounded(), Is.True);
            support.SetActive(false);
            if (interrupt)
            {
                hero.ControlsEnabled = false;
                hero.ControlsEnabled = true;
            }
            Assert.That(hero.RefreshGrounded(), Is.False);
            Assert.That(hero.TryJump(), Is.EqualTo(!interrupt));
            Assert.That(hero.TryJump(), Is.False, "The same ground contact cannot grant two jumps.");
        }

        [UnityTest]
        public IEnumerator LateJumpExpiresWhileFalling()
        {
            Floor();
            var support = (GameObject)cleanup[0];
            var hero = Actor<PlayerActor2D>(Data(ObjectKind.Player), new Vector2(0, .51f), true);
            Physics2D.SyncTransforms();
            Assert.That(hero.RefreshGrounded(), Is.True);
            support.SetActive(false);
            yield return new WaitForSeconds(.13f);
            Assert.That(hero.TryJump(), Is.False);
        }

        [UnityTest]
        public IEnumerator BufferedLandingJumpDoesNotRepeatWhileHeld()
        {
            Floor();
            var data = Data(ObjectKind.Player);
            data.player.combat.inputBuffer = .2f;
            data.player.jumpForce = 5;
            var hero = Actor<PlayerActor2D>(data, new Vector2(0, .69f), true);
            hero.Body.linearVelocity = Vector2.down * 1.6f;
            Physics2D.SyncTransforms();
            Assert.That(hero.RefreshGrounded(), Is.False);
            Press(keys.cKey);
            yield return new WaitForSeconds(.25f);
            Assert.That(hero.Body.linearVelocity.y, Is.GreaterThan(0));
            yield return new WaitForSeconds(1.25f);
            Assert.That(hero.IsGrounded, Is.True);
            Release(keys.cKey);
        }
        [UnityTest] public IEnumerator PlayerIsSelfContainedAndArrowCControlsMoveAndLand()
        {
            Floor();var source=Data(ObjectKind.Player);var player=Actor<PlayerActor2D>(source,new Vector2(0,.51f),true);
            source.core.maxHealth=999;
            Assert.AreEqual(20,player.MaxHealth);Assert.AreSame(player.Data,player.Definition.Data);
            Assert.AreEqual(1,player.GetComponents<MonoBehaviour>().Length);
            yield return new WaitForSeconds(.12f);
            Assert.IsTrue(player.IsGrounded);
            float x=player.Body.position.x;
            Press(keys.wKey);yield return new WaitForSeconds(.1f);Release(keys.wKey);yield return null;
            Assert.That(player.Body.position.x,Is.EqualTo(x).Within(.03f));
            Press(keys.rightArrowKey);yield return new WaitForSeconds(.22f);Release(keys.rightArrowKey);yield return null;
            Assert.Greater(player.Body.position.x,x+.3f);
            Press(keys.cKey);yield return null;Release(keys.cKey);yield return new WaitForSeconds(.12f);
            Assert.Greater(player.Body.position.y,.8f);Assert.IsFalse(player.IsGrounded);
            yield return new WaitForSeconds(1.5f);
            Assert.IsTrue(player.IsGrounded);Assert.That(player.Body.position.y,Is.EqualTo(.5f).Within(.12f));
            Assert.AreEqual(1,player.GetComponents<MonoBehaviour>().Length);
            Assert.IsNull(player.GetComponent<ObjectPlayerController2D>());Assert.IsNull(player.GetComponent<ObjectAudioController2D>());
        }
        [UnityTest] public IEnumerator StandaloneAttackHitsOnceAndControlsGateDoesNotRemoveDamageActor()
        {
            var player=Actor<PlayerActor2D>(Data(ObjectKind.Player),Vector2.zero);
            var enemy=Actor<EnemyActor2D>(Data(ObjectKind.Monster),new Vector2(1.1f,0));enemy.BrainEnabled=false;
            Physics2D.SyncTransforms();yield return null;
            Press(keys.zKey);yield return null;Release(keys.zKey);yield return new WaitForSeconds(.35f);
            Assert.AreEqual(18,enemy.CurrentHealth,"One input must not be processed by both manager and actor.");
            player.ControlsEnabled=false;
            Assert.Contains(player,new List<ObjectActor2D>(ObjectMakerRegistry.Actors));
            int health=player.CurrentHealth;
            Assert.IsTrue(player.TryReceiveDamage(new ObjectDamageRequest(2,enemy.gameObject,enemy.transform.position,0,0,ObjectDamageCause.Contact)));
            Assert.AreEqual(health-2,player.CurrentHealth);
            Assert.AreEqual(1,enemy.GetComponents<MonoBehaviour>().Length);
            Assert.IsNull(enemy.GetComponent<ObjectMonsterBrain2D>());Assert.IsNull(enemy.GetComponent<ObjectFxController2D>());
        }
        [UnityTest] public IEnumerator ActiveSwingCatchesLateEntryOnlyOnceAndKeepsItsFacing()
        {
            Vector2 lane = new Vector2(4200, 2000);
            var data = Data(ObjectKind.Player);
            data.player.attacks[0].inputDelaySeconds = 0;
            data.player.attacks[0].activeSeconds = .18f;
            var player = Actor<PlayerActor2D>(data, lane);
            var rear = Actor<EnemyActor2D>(Data(ObjectKind.Monster), lane + Vector2.left * .3f);
            var late = Actor<EnemyActor2D>(Data(ObjectKind.Monster), lane + Vector2.right * 4);
            rear.BrainEnabled = late.BrainEnabled = false;
            late.gameObject.AddComponent<CircleCollider2D>();
            Physics2D.SyncTransforms();
            player.SetFacing(1);
            Assert.IsTrue(player.TryStartAttack(0));
            player.SetMoveInput(-1);
            Assert.IsTrue(player.IsFacingRight);
            player.SetMoveInput(0);
            Assert.AreEqual(20, late.CurrentHealth);
            late.Body.position = lane + Vector2.right * .25f;
            Physics2D.SyncTransforms();
            yield return new WaitForSeconds(.26f);
            Assert.AreEqual(18, late.CurrentHealth, "Late point-blank entry and duplicate colliders count as one strike.");
            Assert.AreEqual(20, rear.CurrentHealth);
        }

        [TestCase(ObjectPlayerAttackPattern.Melee)]
        [TestCase(ObjectPlayerAttackPattern.GrowingThrust)]
        [TestCase(ObjectPlayerAttackPattern.Dash)]
        public void WallBlocksAttacksButTriggerDoesNot(ObjectPlayerAttackPattern pattern)
        {
            Vector2 lane = new Vector2(4300, 2000);
            var data = Data(ObjectKind.Player);
            var attack = data.player.attacks[0];
            attack.pattern = pattern;
            attack.range = 4;
            attack.obstacleMask = 1 << 15;
            attack.inputDelaySeconds = attack.activeSeconds = attack.recoverySeconds = attack.cooldownSeconds = 0;
            var player = Actor<PlayerActor2D>(data, lane);
            var target = Actor<EnemyActor2D>(Data(ObjectKind.Monster), lane + Vector2.right * 1.6f);
            target.BrainEnabled = false;
            var wall = new GameObject("Wall") { layer = 15 };
            cleanup.Add(wall);
            wall.transform.position = lane + Vector2.right * .85f;
            var collider = wall.AddComponent<BoxCollider2D>();
            collider.size = new Vector2(.12f, 3);
            Physics2D.SyncTransforms();
            player.SetFacing(1);
            Assert.IsTrue(player.TryStartAttack(0));
            Assert.AreEqual(20, target.CurrentHealth);
            collider.isTrigger = true;
            Physics2D.SyncTransforms();
            Assert.IsTrue(player.TryStartAttack(0));
            Assert.AreEqual(18, target.CurrentHealth);
        }

        [UnityTest] public IEnumerator BufferedSkillAfterRecoveryReportsItsOwnCooldownAndFreezesOnPause()
        {
            Vector2 lane = new Vector2(4400, 2000);
            var data = Data(ObjectKind.Player);
            data.player.combat.inputBuffer = .2f;
            var quick = data.player.attacks[0];
            quick.inputDelaySeconds = quick.activeSeconds = 0;
            quick.recoverySeconds = .12f;
            var heavy = quick.Clone();
            heavy.key = Key.X;
            heavy.cooldownSeconds = .65f;
            data.player.attacks.Add(heavy);
            var player = Actor<PlayerActor2D>(data, lane);
            var target = Actor<EnemyActor2D>(Data(ObjectKind.Monster), lane + Vector2.right);
            target.BrainEnabled = false;
            var impacts = new List<ObjectImpactKind>();
            target.Damaged += hit => impacts.Add(hit.Request.Impact);
            player.SetFacing(1);
            Physics2D.SyncTransforms();
            Assert.IsTrue(player.TryStartAttack(0));
            yield return null;
            Press(keys.xKey);
            yield return null;
            Release(keys.xKey);
            yield return new WaitForSeconds(.34f);
            CollectionAssert.AreEqual(new[] { ObjectImpactKind.Light, ObjectImpactKind.Heavy }, impacts);
            Assert.Zero(player.GetAttackCooldownRemaining(0));
            Assert.Zero(player.GetAttackCooldownRemaining(-1));
            Assert.IsFalse(player.TryStartAttack(1));
            Time.timeScale = 0;
            yield return null;
            float remaining = player.GetAttackCooldownRemaining(1);
            Assert.Greater(remaining, 0);
            yield return new WaitForSecondsRealtime(.05f);
            Assert.AreEqual(remaining, player.GetAttackCooldownRemaining(1));
            Time.timeScale = 1;
            yield return new WaitForSeconds(remaining + .05f);
            Assert.Zero(player.GetAttackCooldownRemaining(1));
        }

        [UnityTest] public IEnumerator RecoilStopsAtTerrainAndFlashUsesThePreRecoilSurface()
        {
            Vector2 lane = new Vector2(4500, 2000);
            var data = Data(ObjectKind.Monster);
            data.hit.blinkSeconds = .15f;
            var target = Actor<EnemyActor2D>(data, lane);
            target.BrainEnabled = false;
            var sprite = target.gameObject.AddComponent<SpriteRenderer>();
            var initial = new Color(.85f, .8f, .9f, .8f);
            sprite.color = initial;
            target.Configure(null, target.Body, target.BodyCollider, target.transform, sprite, null);
            var wall = new GameObject("Wall") { layer = 15 };
            cleanup.Add(wall);
            wall.transform.position = lane + Vector2.right;
            var obstacle = wall.AddComponent<BoxCollider2D>();
            obstacle.size = new Vector2(.1f, 3);
            Physics2D.SyncTransforms();
            Vector2 point = default;
            target.Damaged += hit => point = hit.ContactPoint;
            var hit = new ObjectDamageRequest(1, null, lane + Vector2.left, 0, 2, ObjectDamageCause.Attack);
            // The physics surface includes the box's contact skin. Capture it before knockback.
            Vector2 beforeRecoil = target.BodyCollider.ClosestPoint(hit.SourcePosition);
            Assert.IsTrue(target.TryReceiveDamage(hit));
            Assert.That(Vector2.Distance(point, beforeRecoil), Is.LessThan(.002f));
            Assert.That(target.Body.position.x, Is.InRange(lane.x + .4f, lane.x + .45f));
            Assert.AreNotEqual(initial, sprite.color);
            Assert.IsTrue(target.TryReceiveDamage(hit));
            yield return new WaitForSecondsRealtime(.25f);
            Assert.AreEqual(initial, sprite.color, "Consecutive hits must restore the authored tint and alpha.");
        }

        [TestCase(-1)]
        [TestCase(1)]
        public void RecoilAndFinalBlowStayInsideCampaignEdges(int direction)
        {
            Vector2 lane = new Vector2(4650, 2000);
            var enemy = Actor<EnemyActor2D>(Data(ObjectKind.Monster), lane + Vector2.right * direction * .9f);
            enemy.TravelBounds = new Vector2(lane.x - 1, lane.x + 1);
            enemy.Body.linearVelocity = new Vector2(direction * 4, -2);
            Physics2D.SyncTransforms();
            float edge = lane.x + direction;
            Assert.IsTrue(enemy.TryReceiveDamage(new ObjectDamageRequest(1, null, lane, 0, .55f, ObjectDamageCause.Attack)));
            Assert.AreEqual(edge, enemy.Body.position.x);
            Assert.Zero(enemy.Body.linearVelocity.x);
            Assert.AreEqual(-2f, enemy.Body.linearVelocity.y, "The side boundary must not arrest a fall.");

            float deathX = float.NaN;
            enemy.Died += defeated => deathX = defeated.Body.position.x;
            Assert.IsTrue(enemy.TryReceiveDamage(new ObjectDamageRequest(20, null, lane, 0, .55f, ObjectDamageCause.Attack)));
            Assert.AreEqual(edge, deathX, "The surrender pose must remain in the arena.");
        }

        [UnityTest] public IEnumerator PursuitStopsAtTheBoundaryButAnAuthoredEscapeCanLeave()
        {
            Vector2 lane = new Vector2(4680, 2000);
            var player = Actor<PlayerActor2D>(Data(ObjectKind.Player), lane);
            player.ControlsEnabled = false;
            EnemyActor2D Spawn(ObjectAIAction action, float offset)
            {
                var data = Data(ObjectKind.Monster);
                data.detection.frontDistance = data.detection.rearDistance = 6;
                data.ai.useLegacyTuning = false;
                var rule = new ObjectAIRule { when = ObjectAICondition.TargetWithinDistance, action = action };
                rule.condition.distance = 6;
                rule.settings.groundMovement = false;
                rule.settings.durationSeconds = Vector2.one;
                data.ai.rules = new List<ObjectAIRule> { rule };
                var enemy = Actor<EnemyActor2D>(data, lane + Vector2.right * offset);
                enemy.TravelBounds = new Vector2(lane.x + offset - .2f, lane.x + offset + .2f);
                return enemy;
            }
            var chasing = Spawn(ObjectAIAction.FollowTarget, -3);
            var escaping = Spawn(ObjectAIAction.FleeTarget, 3);
            Physics2D.SyncTransforms();
            yield return new WaitForSeconds(.23f);
            Assert.That(chasing.Body.position.x, Is.EqualTo(lane.x - 2.8f).Within(.002f));
            Assert.Greater(escaping.Body.position.x, lane.x + 3.2f);
        }

        [TestCase(false, false, 15)]
        [TestCase(true, false, 20)]
        [TestCase(false, true, 20)]
        public void BossChargeCommitsToItsWarningAndDealsAuthoredDamageOnce(bool evade, bool interrupt, int health)
        {
            var lane = new Vector2(4700, 2000);
            var player = Actor<PlayerActor2D>(Data(ObjectKind.Player), lane + Vector2.right);
            var boss = Actor<EnemyActor2D>(Data(ObjectKind.Monster), lane);
            boss.Data.hit.interruptCurrentAction = true;
            boss.specialAttack.enabled = true;
            boss.specialAttack.technique = EnemyActor2D.SpecialTechnique.HeavyCharge;
            boss.specialAttack.damage = 5;
            boss.specialAttack.interval = 1;
            boss.specialAttack.warning = .25f;
            var signals = new List<string>();
            boss.ConfigureSpecial(() => player, () => true, null, null, (cue, _) => signals.Add(cue));
            for (int i = 0; signals.Count == 0 && i < 200; i++) boss.Special.PhysicsTick();
            CollectionAssert.AreEqual(new[] { "Enemy.BossTell" }, signals);
            Assert.IsTrue(boss.IsFacingRight);
            Assert.AreEqual(20, player.CurrentHealth, "The anticipation itself cannot damage the player.");
            if (evade) player.Body.position = lane + Vector2.left;
            if (interrupt) boss.TryReceiveDamage(new ObjectDamageRequest(1, player.gameObject, player.Body.position,
                0f, .05f, ObjectDamageCause.Attack));
            Physics2D.SyncTransforms();
            for (float t = 0; t < .55f; t += Time.fixedDeltaTime) boss.Special.PhysicsTick();
            Assert.AreEqual(health, player.CurrentHealth);
            Assert.IsTrue(boss.IsFacingRight, "A telegraphed charge cannot reverse after a successful evade.");
            Assert.AreEqual(1, signals.Count);
        }

        [UnityTest] public IEnumerator EnemyFindsPlayerWithoutManagerAndDisablingBrainStopsContact()
        {
            Floor();var player=Actor<PlayerActor2D>(Data(ObjectKind.Player),new Vector2(2,.5f));player.ControlsEnabled=false;
            var enemy=Actor<EnemyActor2D>(Data(ObjectKind.Monster),new Vector2(0,.5f));
            Physics2D.SyncTransforms();yield return new WaitForSeconds(.25f);
            Assert.AreEqual(player,enemy.Target);
            enemy.BrainEnabled=false;
            int health=player.CurrentHealth;
            enemy.SendMessage("OnTriggerStay2D",player.BodyCollider,SendMessageOptions.RequireReceiver);
            Assert.AreEqual(health,player.CurrentHealth);
        }

        [UnityTest] public IEnumerator DisabledEnemyBodiesStayNonBlockingAcrossSpawnAndPooling()
        {
            var origin = new Vector2(4000, 2000);
            var enemy = Actor<EnemyActor2D>(Data(ObjectKind.Monster), origin);
            enemy.enabled = false;
            var playerData = Data(ObjectKind.Player); playerData.player.groundMask = ~0;
            var player = Actor<PlayerActor2D>(playerData, origin + Vector2.up);
            player.ControlsEnabled = false;
            Physics2D.SyncTransforms();
            Assert.IsTrue(Physics2D.GetIgnoreCollision(player.BodyCollider, enemy.BodyCollider));
            Assert.IsFalse(player.RefreshGrounded(), "An actor body is never terrain, even with an all-layer mask.");
            enemy.BodyCollider.enabled = false;
            yield return new WaitForFixedUpdate();
            enemy.BodyCollider.enabled = true;
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(Physics2D.GetIgnoreCollision(player.BodyCollider, enemy.BodyCollider));
            enemy.gameObject.SetActive(false);
            yield return new WaitForFixedUpdate();
            enemy.gameObject.SetActive(true);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(Physics2D.GetIgnoreCollision(player.BodyCollider, enemy.BodyCollider));
            player.gameObject.SetActive(false);
            yield return new WaitForFixedUpdate();
            player.gameObject.SetActive(true);
            Assert.IsTrue(Physics2D.GetIgnoreCollision(player.BodyCollider, enemy.BodyCollider));
            var laterEnemy = Actor<EnemyActor2D>(Data(ObjectKind.Monster), origin + Vector2.right * 4);
            laterEnemy.BrainEnabled = false;
            Assert.IsTrue(Physics2D.GetIgnoreCollision(player.BodyCollider, laterEnemy.BodyCollider));
        }

        [UnityTest] public IEnumerator ReorderedAttacksKeepShiftTapRollAndHoldSprint()
        {
            Floor();var data=Data(ObjectKind.Player);
            var melee=data.player.attacks[0];
            data.player.attacks=new List<ObjectPlayerAttack> {
                new ObjectPlayerAttack {key=Key.X,pattern=ObjectPlayerAttackPattern.Projectile},
                new ObjectPlayerAttack {key=Key.LeftShift,pattern=ObjectPlayerAttackPattern.Dash,damage=0,
                    inputDelaySeconds=0,activeSeconds=.24f,recoverySeconds=.08f,cooldownSeconds=.2f,dashSpeed=12},
                melee};
            var player=Actor<PlayerActor2D>(data,new Vector2(0,.51f),true);
            int rolls=0,rollSlot=-1,strikeSlot=-1;
            player.Combat.DodgeStarted += () => { ++rolls; rollSlot=player.CurrentAttackIndex; };
            player.Combat.StrikeStarted += _ => strikeSlot=player.CurrentAttackIndex;
            yield return new WaitForSeconds(.12f);
            Press(keys.rightArrowKey);yield return null;Press(keys.leftShiftKey);
            yield return new WaitForSeconds(.25f);
            Assert.IsTrue(player.IsRunning);Assert.IsFalse(player.Combat.IsDodging);
            Release(keys.leftShiftKey);yield return null;Release(keys.rightArrowKey);yield return new WaitForSeconds(.1f);
            Assert.IsFalse(keys.leftShiftKey.isPressed);Assert.IsFalse(keys.rightArrowKey.isPressed);
            Assert.IsFalse(player.Combat.IsDodging);
            Assert.Zero(rolls,"A held sprint must not roll on release.");
            Press(keys.leftShiftKey);yield return new WaitForSeconds(.04f);
            Release(keys.leftShiftKey);
            yield return new WaitForSeconds(.04f);
            Assert.AreEqual(1,rolls,"A short tap after sprinting must roll once.");Assert.AreEqual(1,rollSlot);
            yield return new WaitForSeconds(.45f);
            Press(keys.zKey);yield return new WaitForSeconds(.04f);Release(keys.zKey);
            Assert.AreEqual(2,strikeSlot);
        }

        [UnityTest] public IEnumerator AilmentIsOwnedByPlayerAndExpiresWhileControlsAreDisabled()
        {
            var player=Actor<PlayerActor2D>(Data(ObjectKind.Player),Vector2.zero);
            var enemy=Actor<EnemyActor2D>(Data(ObjectKind.Monster),new Vector2(4,0));enemy.BrainEnabled=false;
            enemy.ailment.effect="마비";enemy.ailment.seconds=.15f;
            Assert.IsTrue(player.TryReceiveDamage(new ObjectDamageRequest(1,enemy.gameObject,enemy.transform.position,0,0,ObjectDamageCause.Attack)));
            yield return null;
            Assert.IsFalse(player.ControlsEnabled);Assert.AreEqual("마비",player.Status.Effect);
            yield return new WaitForSeconds(.23f);
            Assert.IsTrue(player.ControlsEnabled);Assert.AreEqual("",player.Status.Effect);
        }

        [UnityTest] public IEnumerator PlayerProjectileUsesInlineFramesAndHasNoExtraBehaviour()
        {
            var texture=new Texture2D(2,1);cleanup.Add(texture);texture.SetPixels(new[]{Color.white,Color.red});texture.Apply();
            var first=Sprite.Create(texture,new Rect(0,0,1,1),Vector2.one*.5f,1);cleanup.Add(first);
            var second=Sprite.Create(texture,new Rect(1,0,1,1),Vector2.one*.5f,1);cleanup.Add(second);
            var effect=new GameObject("InlineTrail");cleanup.Add(effect);effect.transform.position=Vector3.up*100;
            effect.AddComponent<SpriteRenderer>().sprite=first;
            var data=Data(ObjectKind.Player);
            data.player.attacks.Add(new ObjectPlayerAttack {key=Key.X,pattern=ObjectPlayerAttackPattern.Projectile,
                inputDelaySeconds=0,activeSeconds=.1f,recoverySeconds=.1f,damage=2,projectileSpeed=6,
                projectileLifetime=2,projectileRadius=.05f,effectPrefab=effect,visualFrames=new[]{first,second},visualFramesPerSecond=8});
            // Other PlayMode fixtures can retain authored terrain in the default physics scene.
            // Keep this projectile's collision lane clear while still exercising real obstacle queries.
            Vector2 lane=new Vector2(2000,2000);
            var player=Actor<PlayerActor2D>(data,lane);
            var enemy=Actor<EnemyActor2D>(Data(ObjectKind.Monster),lane+Vector2.right*4);enemy.BrainEnabled=false;
            Physics2D.SyncTransforms();
            foreach (var collider in Physics2D.OverlapBoxAll(lane+Vector2.right*2,new Vector2(5,1),0))
            {
                var actor=collider.GetComponentInParent<ObjectActor2D>();
                Assert.IsTrue(actor==player || actor==enemy,"Projectile fixture lane contains an unrelated collider: "+collider.name);
            }
            yield return null;
            Press(keys.xKey);yield return new WaitForSeconds(.04f);Release(keys.xKey);
            yield return new WaitForSeconds(.14f);
            var trail=GameObject.Find("InlineTrail(Clone)");Assert.IsNotNull(trail);
            Assert.AreEqual(0,trail.GetComponents<MonoBehaviour>().Length);
            Assert.AreEqual(second,trail.GetComponent<SpriteRenderer>().sprite);
            yield return new WaitForSeconds(.6f);
            Assert.AreEqual(18,enemy.CurrentHealth);Assert.IsFalse(trail);
            yield return new WaitForSeconds(.4f);
            player.SetFacing(-1);Press(keys.xKey);yield return new WaitForSeconds(.04f);Release(keys.xKey);
            trail=GameObject.Find("InlineTrail(Clone)");Assert.IsNotNull(trail);
            player.ForceDeath();yield return null;
            Assert.IsFalse(trail,"Player projectiles must be removed with their owner.");
        }

        [UnityTest] public IEnumerator EnemyProjectileSurvivesShooterDeathWithoutAnyExtraBehaviour()
        {
            var player=Actor<PlayerActor2D>(Data(ObjectKind.Player),new Vector2(3,0));player.ControlsEnabled=false;
            var data=Data(ObjectKind.Monster);data.core.attackPower=1;data.movement.groundWalker=false;data.attack.contactDamage=0;
            data.ai.useLegacyTuning=false;
            var rule=new ObjectAIRule {when=ObjectAICondition.TargetWithinDistance,action=ObjectAIAction.Shoot};
            rule.condition.distance=5;rule.settings.groundMovement=false;rule.settings.damage=1;rule.settings.attackRange=5;
            rule.settings.prepareSeconds=.02f;rule.settings.activeSeconds=.02f;rule.settings.recoverySeconds=.02f;
            rule.settings.cooldownSeconds=2;rule.settings.projectileSpeed=6;rule.settings.projectileLifetime=1;
            data.ai.rules=new List<ObjectAIRule>{rule};
            var enemy=Actor<EnemyActor2D>(data,Vector2.zero);enemy.ForceTarget(player);
            GameObject projectile=null;float timeout=Time.realtimeSinceStartup+1;
            while(!projectile && Time.realtimeSinceStartup<timeout) {yield return null;projectile=GameObject.Find("EnemyActor2D_Projectile");}
            Assert.IsNotNull(projectile);cleanup.Add(projectile);Assert.AreEqual(0,projectile.GetComponents<MonoBehaviour>().Length);
            Time.timeScale=0;yield return new WaitForSecondsRealtime(.08f);Assert.AreEqual(20,player.CurrentHealth);Time.timeScale=1;
            enemy.ForceDeath();yield return null;Assert.IsTrue(projectile);
            yield return new WaitForSeconds(.55f);
            Assert.AreEqual(19,player.CurrentHealth);Assert.IsFalse(projectile);
        }
        [UnityTest] public IEnumerator PlayerOwnsLoadoutBonusesAndBuffExpiryWithoutManager()
        {
            var player=Actor<PlayerActor2D>(Data(ObjectKind.Player),Vector2.zero);
            player.Loadout.Configure(player.Data);
            player.Loadout.Apply(4,2,.5f,1,new int[0],new int[0]);
            Assert.AreEqual(24,player.MaxHealth);Assert.AreEqual(2,player.Data.core.defense);
            Assert.AreEqual(3,player.Data.player.attacks[0].damage);
            player.Loadout.BoostStrength(.12f,3);player.Loadout.BoostSpeed(.12f,1.25f);
            yield return new WaitForSeconds(.04f);
            Assert.AreEqual(6,player.Data.player.attacks[0].damage);
            Assert.That(player.Data.core.moveSpeed,Is.EqualTo(5.75f).Within(.001f));
            player.ControlsEnabled=false;
            yield return new WaitForSeconds(.2f);
            Assert.AreEqual(6,player.Data.player.attacks[0].damage,"A modal/disabled player pauses consumable timers.");
            player.ControlsEnabled=true;
            yield return new WaitForSeconds(.2f);
            Assert.AreEqual(3,player.Data.player.attacks[0].damage);
            Assert.That(player.Data.core.moveSpeed,Is.EqualTo(4.5f).Within(.001f));
        }
        [UnityTest] public IEnumerator EnemyOwnsConfiguredFallDeathWithoutManager()
        {
            var enemy=Actor<EnemyActor2D>(Data(ObjectKind.Monster),new Vector2(0,-4));
            enemy.TravelBounds=new Vector2(-10,10);
            enemy.DeathBelow=-3;enemy.BrainEnabled=false;
            bool died=false;enemy.Died+=_=>died=true;
            yield return null;
            Assert.IsFalse(died,"An event that pauses the enemy also pauses fall death.");
            enemy.BrainEnabled=true;
            yield return null;yield return null;
            Assert.IsTrue(died,"No scene manager should be required to kill a fallen enemy.");
        }

    }
}
