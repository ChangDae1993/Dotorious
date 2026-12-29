#if UNITY_EDITOR
using System;
using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace JYW.Game.ObjectMaker.Tests
{
    public sealed class CampaignEnemyCombatTests
    {
        private GameObject fixture;
        private PlayerActor2D hero;
        private readonly Vector2 origin = new Vector2(3600, 2000);
        private float oldScale;

        [SetUp]
        public void Prepare()
        {
            oldScale = Time.timeScale;
            Time.timeScale = 1f;
            fixture = new GameObject("Enemy combat fixture");
            var floor = new GameObject("Arena") { layer = 15 };
            floor.transform.SetParent(fixture.transform);
            floor.transform.position = origin + Vector2.down * .5f;
            floor.AddComponent<BoxCollider2D>().size = new Vector2(28, 1);
            var heroObject = new GameObject("Stationary hero");
            heroObject.transform.SetParent(fixture.transform);
            heroObject.transform.position = origin + new Vector2(4.9f, .83f);
            var body = heroObject.AddComponent<Rigidbody2D>();
            body.bodyType = RigidbodyType2D.Kinematic;
            var collider = heroObject.AddComponent<BoxCollider2D>();
            collider.size = new Vector2(1, 1.65f);
            hero = heroObject.AddComponent<PlayerActor2D>();
            hero.Configure(null, body, collider, heroObject.transform, null, null);
            var data = ObjectDefinitionData.CreateSG001();
            data.kind = ObjectKind.Player;
            data.core.maxHealth = 50;
            data.core.defense = 0;
            hero.SetPrefabData(data);
            hero.ControlsEnabled = false;
        }

        [TearDown]
        public void Restore()
        {
            if (fixture) Object.DestroyImmediate(fixture);
            Time.timeScale = oldScale;
        }

        private EnemyActor2D Spawn(string name, float x = 0)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Enemies/" + name + ".prefab");
            Assert.IsTrue(prefab, name);
            var enemy = Object.Instantiate(prefab, origin + new Vector2(x, 1.05f), Quaternion.identity,
                fixture.transform).GetComponent<EnemyActor2D>();
            enemy.ConfigureSpecial(() => hero, () => true, () => new Vector2(origin.x - 13, origin.x + 13), null, null);
            enemy.EnableCampaignCombat();
            enemy.SetFacing(-1f);
            Physics2D.SyncTransforms();
            return enemy;
        }

        private static IEnumerator Until(Func<bool> ready, string label)
        {
            float end = Time.time + 3f;
            while (!ready() && Time.time < end) yield return null;
            Assert.IsTrue(ready(), label);
        }

        private void Hit(EnemyActor2D enemy, ObjectCombatMove move, int damage = 1)
        {
            var request = new ObjectDamageRequest(damage + enemy.Data.core.defense, hero.gameObject,
                hero.Body.position, 0, .05f, ObjectDamageCause.Attack, move: move);
            Assert.IsTrue(enemy.TryReceiveDamage(request), move.ToString());
        }

        [Test]
        public void CampaignArmorMitigatesHeavyHitsWithoutNegatingLightEnemiesOrPiercingDodge()
        {
            var enemy = Spawn("경계병 캡스트");
            bool Strike(int amount) => hero.TryReceiveDamage(new ObjectDamageRequest(amount,
                enemy.gameObject, enemy.Body.position, 0, 0, ObjectDamageCause.Attack));
            hero.Data.core.defense = 1;
            int before = hero.CurrentHealth;
            Assert.IsTrue(Strike(1));
            Assert.IsTrue(Strike(3));
            Assert.AreEqual(before - 3, hero.CurrentHealth);
            hero.Data.core.defense = int.MaxValue;
            Assert.IsFalse(Strike(3));
            Assert.AreEqual(before - 3, hero.CurrentHealth);
        }

        [UnityTest]
        public IEnumerator FrontGuardReducesOnlyLightFrontalHitsDuringTheTell()
        {
            var boss = Spawn("독 사수 포이즌");
            yield return Until(() => boss.GuardsFront, "Archer should commit to a shot.");
            int initial = boss.CurrentHealth;
            ObjectDamageResult result = default;
            boss.Damaged += h => result = h;
            void HitFrom(float side, ObjectImpactKind impact)
            {
                float facing = boss.IsFacingRight ? 1f : -1f;
                var origin = boss.Body.position + Vector2.right * (side * facing);
                Assert.IsTrue(boss.TryReceiveDamage(new ObjectDamageRequest(6, hero.gameObject, origin,
                    0, 0, ObjectDamageCause.Attack, impact)));
            }
            HitFrom(1, ObjectImpactKind.Light);
            Assert.IsTrue(result.Guarded);
            Assert.AreEqual(3, result.AppliedDamage);
            HitFrom(-1, ObjectImpactKind.Light);
            Assert.IsFalse(result.Guarded);
            HitFrom(1, ObjectImpactKind.Heavy);
            Assert.IsFalse(result.Guarded);
            Assert.AreEqual(initial - 15, boss.CurrentHealth);
        }

        [UnityTest]
        public IEnumerator OpeningMachineWarnsFromItsAuthoredGapAndLeavesOneOpening()
        {
            var boss = Spawn("오일 수확 기계");
            int hits = 0;
            hero.Damaged += _ => ++hits;
            yield return Until(() => boss.IsTelegraphing, "The machine must initiate at the 4.9 m arrival gap.");
            Assert.IsTrue(boss.IsFacingRight);
            Assert.IsFalse(boss.GuardsFront, "The introductory boss has no frontal guard.");
            Hit(boss, ObjectCombatMove.Normal);
            yield return new WaitForSeconds(.3f);
            Assert.IsTrue(boss.IsTelegraphing, "An ordinary punch cannot cancel a committed rush.");
            Assert.Greater(boss.TelegraphProgress, 0);
            Assert.Greater(Mathf.DeltaAngle(0, boss.SpriteRenderer.transform.localEulerAngles.z), .5f,
                "The machine must lean back, with the warning still visible.");
            Assert.That(boss.Body.rotation, Is.EqualTo(0f).Within(.01f), "Only the artwork should lean.");
            Assert.Zero(hits);
            yield return Until(() => boss.IsExposed, "The rush must end in recovery.");
            Assert.AreEqual(1, hits);
            Assert.That(boss.Body.position.x - origin.x, Is.InRange(3.6f, 4.25f));
            Assert.Greater(boss.ExposureRemaining, .6f);
            Assert.IsFalse(boss.IsTelegraphing);
        }

        [UnityTest]
        public IEnumerator LeavingTheVentAvoidsItAndCounterStopsTheReturningSaw()
        {
            var boss = Spawn("오일 수확 기계");
            Hit(boss, ObjectCombatMove.Normal, Mathf.CeilToInt(boss.MaxHealth * .5f));
            Assert.IsTrue(boss.IsEnraged);
            yield return Until(() => boss.IsTelegraphing, "First vent");
            Assert.AreEqual("과열 분출", boss.AttackCue);
            hero.transform.position = hero.Body.position = origin + new Vector2(-.7f, .83f);
            Physics2D.SyncTransforms();
            yield return Until(() => boss.State == ObjectBrainState.AttackActive, "Committed vent");
            Assert.IsTrue(boss.IsFacingRight, "The warning cannot pivot when the hero crosses it.");
            yield return Until(() => boss.IsTelegraphing, "The saw must have its own tell.");
            Assert.AreEqual("되돌아오는 톱날", boss.AttackCue);
            Assert.IsFalse(boss.IsFacingRight);
            Assert.AreEqual(hero.MaxHealth, hero.CurrentHealth);
            Hit(boss, ObjectCombatMove.Counter);
            Assert.IsFalse(boss.IsTelegraphing);
            Assert.That(boss.ExposureRemaining, Is.EqualTo(1.25f).Within(.001f));
            yield return new WaitForSeconds(.7f);
            Assert.IsTrue(boss.IsExposed);
            Assert.AreEqual(hero.MaxHealth, hero.CurrentHealth);
        }

        [UnityTest]
        public IEnumerator MachineKeepsThePunishWindowAndBackstepsIntoTheSecondPhase()
        {
            var boss = Spawn("오일 수확 기계");
            yield return Until(() => boss.IsExposed, "First punish window");
            float opened = Time.time;
            hero.transform.position = hero.Body.position = boss.Body.position + Vector2.right * 1.2f;
            Physics2D.SyncTransforms();
            Hit(boss, ObjectCombatMove.Normal, Mathf.CeilToInt(boss.MaxHealth * .5f));
            float endOfPass = boss.Body.position.x;
            Assert.IsTrue(boss.IsEnraged);
            yield return new WaitForSeconds(.55f);
            Assert.IsTrue(boss.IsExposed, "Crossing half health must not cancel a successful dodge's reward.");
            Assert.AreEqual(1, boss.PhaseNumber);
            yield return Until(() => boss.IsChangingPhase, "Machine backs out after the full opening.");
            Assert.AreEqual(2, boss.PhaseNumber);
            Assert.IsFalse(boss.IsTelegraphing);
            Assert.Less(boss.PhaseTransitionProgress, .2f);
            float changed = Time.time;
            yield return Until(() => boss.IsTelegraphing, "Overheated vent");
            Assert.IsFalse(boss.IsChangingPhase);
            Assert.AreEqual(1f, boss.PhaseTransitionProgress);
            Assert.AreEqual("과열 분출", boss.AttackCue);
            Assert.That(Time.time - changed, Is.InRange(.58f, .79f));
            Assert.Less(boss.Body.position.x, endOfPass - .45f);
            Assert.Less(Time.time - opened, 1.7f, "Only the opening and visible phase change are expected.");
            float warning = Time.time;
            yield return Until(() => boss.State == ObjectBrainState.AttackActive, "Second phase attack");
            Assert.Greater(Time.time - warning, .48f, "The next roll needs its own readable warning.");
            Assert.Less(Time.time - opened, 2.55f);
        }

        [UnityTest]
        public IEnumerator GroundMarksReachTheHeroAtTheEdgeOfTheBossArtMargin()
        {
            hero.TravelBounds = new Vector2(origin.x - 13.45f, origin.x + 13.45f);
            hero.transform.position = hero.Body.position = origin + new Vector2(13.25f, .83f);
            var boss = Spawn("오일 수확 기계", 8f);
            boss.TravelBounds = new Vector2(origin.x - 11f, origin.x + 11f);
            boss.SetFacing(1f);
            Hit(boss, ObjectCombatMove.Normal, Mathf.CeilToInt(boss.MaxHealth * .5f));
            yield return Until(() => boss.AttackCue == "과열 분출", "Expected a marked vent.");
            Assert.AreEqual(hero.MaxHealth, hero.CurrentHealth);
            yield return Until(() => hero.CurrentHealth < hero.MaxHealth, "The room edge must not hide the vent.");
            Assert.AreEqual(ObjectBrainState.AttackActive, boss.State);
            Assert.LessOrEqual(boss.Body.position.x, boss.TravelBounds.Value.y);
        }

        [UnityTest]
        public IEnumerator ALongRangeAcornProvokesAPursuitBeforeARangedBossCanFire()
        {
            // A stationary shooter in 1-9 and 4-6 can land a throw from
            // beyond the patrol radius plus the boss's natural firing range.
            var boss = Spawn("라타토스크", -10.2f);
            yield return new WaitForSeconds(.26f);
            Assert.IsNull(boss.Target);
            var spot = boss.Body.position;
            var shot = new ObjectDamageRequest(boss.Data.core.defense + 1, hero.gameObject,
                spot + Vector2.right * .51f, .1f, .04f, ObjectDamageCause.Attack);
            Assert.IsTrue(boss.TryReceiveDamage(shot));
            yield return new WaitForSeconds(.68f);
            Assert.AreSame(hero, boss.Target);
            Assert.Greater(boss.Body.position.x, spot.x + 1.55f);
            Assert.IsFalse(boss.IsTelegraphing, "Close the gap before returning fire.");
            yield return Until(() => boss.IsTelegraphing, "The boss stayed passive under ranged fire.");
            Assert.Greater(boss.Body.position.x - boss.SpawnPosition.x, boss.Data.chase.maxDistanceFromSpawn);
            Assert.Less(Mathf.Abs(boss.Body.position.x - hero.Body.position.x), 5.85f);
            Assert.AreEqual(hero.MaxHealth, hero.CurrentHealth);
        }

        [UnityTest]
        public IEnumerator AShotInFlightDoesNotExposeAPlayerWhoMovedBehindCover()
        {
            var boss = Spawn("라타토스크", -8f);
            yield return new WaitForSeconds(.26f);
            var wall = new GameObject("Cover") { layer = 15 };
            wall.transform.SetParent(fixture.transform);
            wall.transform.position = origin + new Vector2(1.4f, 1.3f);
            wall.AddComponent<BoxCollider2D>().size = new Vector2(.26f, 2.6f);
            Physics2D.SyncTransforms();
            var shot = new ObjectDamageRequest(boss.Data.core.defense + 1, hero.gameObject,
                boss.Body.position + Vector2.right * .51f, .1f, .04f, ObjectDamageCause.Attack);
            Assert.IsTrue(boss.TryReceiveDamage(shot));
            yield return new WaitForSeconds(.68f);
            Assert.IsNull(boss.Target);
            Assert.IsFalse(boss.IsTelegraphing);
            Assert.AreEqual(hero.MaxHealth, hero.CurrentHealth);
        }

        [UnityTest]
        public IEnumerator EnragedFortressBossCannotAttackAnEmptyRoom()
        {
            var boss = Spawn("라타토스크", -8f);
            Hit(boss, ObjectCombatMove.Normal, Mathf.CeilToInt(boss.MaxHealth * .5f));
            yield return new WaitForSeconds(.28f);
            Assert.IsTrue(boss.IsEnraged);
            Assert.IsFalse(boss.IsTelegraphing);
            Assert.IsNull(boss.Target);
            hero.transform.position = hero.Body.position = boss.Body.position + Vector2.right * 2.5f;
            Physics2D.SyncTransforms();
            yield return Until(() => boss.IsTelegraphing, "The phase attack can start when a target arrives.");
            Assert.AreEqual(ObjectAttackPattern.Charge, boss.ActiveRule.settings.attackPattern);
            Assert.AreEqual(ObjectAttackPattern.AreaPulse, boss.TelegraphPattern);
            Assert.AreEqual("톱니바퀴 협공", boss.AttackCue);
            Assert.IsTrue(boss.GuardsFront);
            hero.transform.position = hero.Body.position = boss.Body.position + Vector2.left * .6f;
            Physics2D.SyncTransforms();
            yield return Until(() => boss.State == ObjectBrainState.AttackActive, "Fortress gears");
            Assert.IsFalse(boss.GuardsFront);
            yield return Until(() => boss.IsTelegraphing, "The converging gears must lead to a distinct aimed shot.");
            Assert.AreEqual(ObjectAttackPattern.SniperBeam, boss.TelegraphPattern);
            Assert.IsFalse(boss.IsFacingRight);
            Assert.AreEqual(hero.MaxHealth, hero.CurrentHealth);
        }

        [UnityTest]
        public IEnumerator PoisonHonoursTheCounterBeforeSteppingOutForSporeAndFan()
        {
            var boss = Spawn("독 사수 포이즌", 3.65f);
            yield return Until(() => boss.IsTelegraphing, "Opening fan");
            Assert.AreEqual(ObjectAttackPattern.TripleProjectile, boss.TelegraphPattern);
            Hit(boss, ObjectCombatMove.Counter, Mathf.CeilToInt(boss.MaxHealth * .5f));
            Assert.IsTrue(boss.IsEnraged);
            float before = boss.Body.position.x;
            yield return new WaitForSeconds(1.06f);
            Assert.IsTrue(boss.IsExposed);
            Assert.IsFalse(boss.GuardsFront);
            Assert.That(boss.Body.position.x, Is.EqualTo(before).Within(.1f));
            yield return Until(() => boss.IsTelegraphing, "Second phase aims before firing.");
            Assert.Less(boss.Body.position.x, before - .6f);
            Assert.AreEqual(ObjectAttackPattern.SingleProjectile, boss.TelegraphPattern);
            Assert.AreEqual("독포자 낙하", boss.AttackCue);
            Assert.IsTrue(boss.GuardsFront);
            yield return Until(() => boss.State == ObjectBrainState.AttackActive, "Aimed shot");
            Assert.AreEqual(hero.MaxHealth, hero.CurrentHealth, "The shot cannot precede its warning.");
            yield return Until(() => boss.IsTelegraphing, "The fan needs another warning.");
            Assert.AreEqual(ObjectAttackPattern.TripleProjectile, boss.TelegraphPattern);
        }

        [UnityTest]
        public IEnumerator ShotSurvivesTheShooterButLeavesWithTheEncounter()
        {
            var boss = Spawn("속박 사벨");
            string shot = boss.name + "_Projectile";
            yield return Until(() => fixture.transform.Find(shot), "A launched shot belongs to its room.");
            var projectile = fixture.transform.Find(shot);
            Object.DestroyImmediate(boss.gameObject);
            yield return null;
            Assert.IsTrue(projectile && projectile.gameObject.activeInHierarchy);
            Object.DestroyImmediate(fixture);
            Assert.IsFalse(projectile, "A previous room cannot hit the next player at the same coordinates.");
        }

        [UnityTest]
        public IEnumerator RamkaStopsAtTheLedgeAndTelegraphsBothCloseStrikes()
        {
            var floor = fixture.transform.Find("Arena").GetComponent<BoxCollider2D>();
            floor.size = new Vector2(12f, 1f);
            floor.offset = Vector2.right * 8.45f;
            var boss = Spawn("람카", 3.55f);
            Hit(boss, ObjectCombatMove.Normal, Mathf.CeilToInt(boss.MaxHealth * .5f));
            yield return Until(() => boss.IsTelegraphing, "Enraged slam");
            Assert.Greater(boss.Body.position.x, floor.bounds.min.x);
            Assert.AreEqual(ObjectAttackPattern.HeavySmash, boss.TelegraphPattern);
            Assert.AreEqual(hero.MaxHealth, hero.CurrentHealth);
            hero.transform.position = hero.Body.position = boss.Body.position + Vector2.left * 1.15f;
            Physics2D.SyncTransforms();
            yield return Until(() => boss.State == ObjectBrainState.AttackActive, "Committed slam");
            Assert.IsTrue(boss.IsFacingRight);
            yield return Until(() => boss.IsTelegraphing, "Ramka turns only on the next warning.");
            Assert.AreEqual(ObjectAttackPattern.HitAndRun, boss.TelegraphPattern);
            Assert.IsFalse(boss.IsFacingRight);
            Assert.AreEqual(hero.MaxHealth, hero.CurrentHealth);
        }

        [UnityTest]
        public IEnumerator TheOpeningRushKeepsItsHeadingThenLaunchesAJumpableBlade()
        {
            var boss = Spawn("오일 수확 기계");
            yield return Until(() => boss.IsTelegraphing, "Rush");
            Assert.AreEqual("전기톱 돌진", boss.AttackCue);
            hero.transform.position = hero.Body.position = origin + new Vector2(-.7f, .83f);
            Physics2D.SyncTransforms();
            yield return Until(() => boss.State == ObjectBrainState.AttackActive, "Rush active");
            Assert.IsTrue(boss.IsFacingRight);
            yield return Until(() => boss.IsExposed, "Opening");
            Assert.AreEqual(hero.MaxHealth, hero.CurrentHealth);
            yield return Until(() => boss.IsTelegraphing, "Second attack");
            Assert.AreEqual("바닥 톱날", boss.AttackCue);
            Assert.IsFalse(boss.IsFacingRight);
            hero.transform.position = hero.Body.position += Vector2.up * 1.3f;
            Physics2D.SyncTransforms();
            yield return Until(() => boss.IsExposed, "Jump over the rolling blade");
            Assert.AreEqual(hero.MaxHealth, hero.CurrentHealth);
            Assert.AreEqual(1, boss.PhaseNumber);
        }

        [UnityTest]
        public IEnumerator MovingAwayFromAWarningDoesNotMoveItsImpact()
        {
            var boss = Spawn("오일 수확 기계");
            Hit(boss, ObjectCombatMove.Normal, Mathf.CeilToInt(boss.MaxHealth * .5f));
            yield return Until(() => boss.IsTelegraphing, "Vent");
            var lockPoint = hero.Body.position;
            hero.transform.position = hero.Body.position = lockPoint + Vector2.right * 1.7f;
            Physics2D.SyncTransforms();
            yield return Until(() => boss.State == ObjectBrainState.AttackActive, "Locked vent");
            yield return new WaitForSeconds(.26f);
            Assert.AreEqual(hero.MaxHealth, hero.CurrentHealth, "The safe side of the warning must remain safe.");
        }

        [UnityTest]
        public IEnumerator VentAndBladeRespectNewWallsAndFloorGaps()
        {
            var boss = Spawn("오일 수확 기계");
            Hit(boss, ObjectCombatMove.Normal, Mathf.CeilToInt(boss.MaxHealth * .5f));
            yield return Until(() => boss.IsTelegraphing, "Vent");
            var wall = new GameObject("Moving wall") { layer = 15 };
            wall.transform.SetParent(fixture.transform);
            wall.transform.position = origin + new Vector2(3.2f, 1f);
            wall.AddComponent<BoxCollider2D>().size = new Vector2(.26f, 2f);
            Physics2D.SyncTransforms();
            yield return Until(() => boss.State == ObjectBrainState.AttackActive, "Blocked impact");
            yield return new WaitForSeconds(.26f);
            Assert.AreEqual(hero.MaxHealth, hero.CurrentHealth);
            Object.DestroyImmediate(wall);
            var floor = fixture.transform.Find("Arena").GetComponent<BoxCollider2D>();
            floor.offset = Vector2.left * 4f;
            floor.size = new Vector2(12f, 1f);
            Physics2D.SyncTransforms();
            yield return Until(() => boss.AttackCue == "되돌아오는 톱날", "Saw");
            yield return Until(() => boss.IsExposed, "A rolling blade stops at the ledge.");
            Assert.AreEqual(hero.MaxHealth, hero.CurrentHealth);
        }

        [UnityTest]
        public IEnumerator ReturningBladeCanCatchTheLandingButNeverHitsTwice()
        {
            var boss = Spawn("오일 수확 기계");
            Hit(boss, ObjectCombatMove.Normal, Mathf.CeilToInt(boss.MaxHealth * .5f));
            yield return Until(() => boss.IsTelegraphing, "Vent");
            hero.transform.position = hero.Body.position = origin + new Vector2(3.65f, 2.3f);
            Physics2D.SyncTransforms();
            yield return Until(() => boss.AttackCue == "되돌아오는 톱날", "Saw");
            yield return Until(() => boss.State == ObjectBrainState.AttackActive, "First pass");
            yield return new WaitForSeconds(.77f);
            Assert.AreEqual(hero.MaxHealth, hero.CurrentHealth);
            hero.transform.position = hero.Body.position = origin + new Vector2(3.65f, .83f);
            Physics2D.SyncTransforms();
            int hits = 0;
            hero.Damaged += _ => ++hits;
            yield return Until(() => boss.IsExposed, "Returning saw");
            Assert.AreEqual(1, hits, "Landing in the return path should cost exactly one hit.");
        }

        [UnityTest]
        public IEnumerator StaggeredBossMakesRoomForThePunchAndResumesItsAttack()
        {
            var standing = hero.Body.position;
            hero.Data.player.attacks.Clear();
            hero.Data.player.attacks.Add(new ObjectPlayerAttack
            {
                key = UnityEngine.InputSystem.Key.Z, pattern = ObjectPlayerAttackPattern.Melee,
                damage = 5, inputDelaySeconds = .045f, activeSeconds = .095f, recoverySeconds = .07f,
                range = 1.12f, hitboxHeight = 1.1f, knockback = .2f
            });
            foreach (string name in new[] { "오일 수확 기계", "독 사수 포이즌", "라타토스크" })
            {
                var boss = Spawn(name, 4.67f);
                boss.ForceTarget(hero);
                Hit(boss, ObjectCombatMove.Counter);
                int hp = boss.CurrentHealth;
                yield return new WaitForSeconds(.13f);
                hero.ControlsEnabled = true;
                hero.SetFacing(-1f);
                Assert.IsTrue(hero.TryStartAttack(0), name);
                yield return new WaitForSeconds(.21f);
                Assert.Less(boss.CurrentHealth, hp, "The opening punch must still connect on " + name);
                Assert.That(standing.x - boss.Body.position.x, Is.InRange(.78f, 1.23f), name);
                Assert.AreEqual(standing, hero.Body.position, "Never move the hero to resolve body overlap.");
                Assert.IsTrue(boss.IsExposed, name);
                hero.ControlsEnabled = false;
                yield return Until(() => boss.IsTelegraphing, "The next warning must follow the opening on " + name);
                Object.DestroyImmediate(boss.gameObject);
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator SabelRecoilsAwayFromBothGatesAndAimsAtTheHeroAfterwards()
        {
            foreach (int side in new[] { -1, 1 })
            {
                hero.transform.position = hero.Body.position = origin + new Vector2(-side * 1.15f, .83f);
                var boss = Spawn("속박 사벨");
                boss.TravelBounds = new Vector2(origin.x - 2.45f, origin.x + 2.45f);
                boss.ForceTarget(hero);
                Hit(boss, ObjectCombatMove.Normal, Mathf.CeilToInt(boss.MaxHealth * .5f));
                yield return Until(() => boss.IsChangingPhase, "Sabel should step away from the hero.");
                yield return Until(() => boss.IsTelegraphing, "Sabel should warn before firing.");
                Assert.That((boss.Body.position.x - origin.x) * side, Is.InRange(2.4f, 2.46f));
                Assert.AreEqual(side < 0, boss.IsFacingRight);
                var endOfRoll = new Vector2(boss.Body.position.x - side * .44f, origin.y + .83f);
                hero.transform.position = hero.Body.position = endOfRoll;
                hero.SetFacing(side);
                Physics2D.SyncTransforms();
                Hit(boss, ObjectCombatMove.Counter);
                Assert.That((boss.Body.position.x - endOfRoll.x) * side, Is.InRange(.4f, .5f));
                yield return new WaitForSeconds(.38f);
                Assert.IsTrue(boss.IsExposed);
                Assert.That((endOfRoll.x - boss.Body.position.x) * side, Is.InRange(.82f, 1f));
                Assert.AreEqual(endOfRoll, hero.Body.position);
                Assert.AreEqual(side > 0, hero.IsFacingRight);
                Hit(boss, ObjectCombatMove.Normal);
                yield return Until(() => boss.IsTelegraphing, "The next attack should follow recovery.");
                Assert.AreEqual(side > 0, boss.IsFacingRight);
                Object.DestroyImmediate(boss.gameObject);
            }
        }

        [UnityTest]
        public IEnumerator SabelWallFollowupRespectsDirectionInputTimeoutAndDefeat()
        {
            hero.Data.player.attacks.Clear();
            hero.Data.player.attacks.Add(new ObjectPlayerAttack
            {
                key = UnityEngine.InputSystem.Key.Z, pattern = ObjectPlayerAttackPattern.Melee,
                damage = 5, inputDelaySeconds = .045f, activeSeconds = .095f, recoverySeconds = .07f,
                range = 1.12f, hitboxHeight = 1.1f, knockback = .2f
            });
            hero.ControlsEnabled = true;
            foreach (var test in new[] { "left", "right", "manual", "released", "late", "defeated" })
            {
                int side = test == "left" ? -1 : 1;
                var standing = origin + new Vector2(side * 2.01f, .83f);
                hero.transform.position = hero.Body.position = standing;
                hero.SetFacing(side);
                var boss = Spawn("속박 사벨", side * 2.45f);
                boss.TravelBounds = new Vector2(origin.x - 2.45f, origin.x + 2.45f);
                boss.ForceTarget(hero);
                Hit(boss, ObjectCombatMove.Counter);
                yield return new WaitForSeconds(test == "late" ? .56f : .31f);
                Assert.AreEqual(side > 0, hero.IsFacingRight, "Do not steer a prior attack.");
                Assert.That((standing.x - boss.Body.position.x) * side, Is.InRange(.82f, 1f));
                int hp = boss.CurrentHealth;
                if (test == "manual" || test == "released") hero.SetMoveInput(side);
                if (test == "released") hero.SetMoveInput(0);
                if (test == "defeated") Hit(boss, ObjectCombatMove.Normal, boss.MaxHealth);
                Assert.IsTrue(hero.TryStartAttack(0), test);
                bool turn = test == "left" || test == "right";
                Assert.AreEqual(turn ? side < 0 : side > 0, hero.IsFacingRight, test);
                hero.SetMoveInput(0);
                yield return new WaitForSeconds(.3f);
                if (turn) Assert.Less(boss.CurrentHealth, hp, "The stationary punch should connect.");
                if (boss) Object.DestroyImmediate(boss.gameObject);
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator RecoveryStepRespectsBridgeEndsWallsAndSlopes()
        {
            var floor = fixture.transform.Find("Arena").GetComponent<BoxCollider2D>();
            var wall = new GameObject("Tower wall") { layer = 15 };
            wall.transform.SetParent(fixture.transform);
            wall.transform.position = origin + new Vector2(5.95f, 1.5f);
            wall.AddComponent<BoxCollider2D>().size = new Vector2(.2f, 3f);
            foreach (string terrain in new[] { "bridge", "wall", "slope" })
            {
                bool slope = terrain == "slope";
                wall.SetActive(terrain == "wall");
                floor.size = new Vector2(terrain == "bridge" ? 11.68f : 28f, 1f);
                floor.transform.position = origin + new Vector2(slope ? 5.1f : 0, -.5f);
                floor.transform.rotation = Quaternion.Euler(0, 0, slope ? 8f : 0);
                var boss = Spawn("오일 수확 기계", 5.08f);
                boss.ForceTarget(hero);
                Hit(boss, ObjectCombatMove.Counter);
                yield return new WaitForSeconds(.41f);
                float dx = boss.Body.position.x - hero.Body.position.x;
                if (slope) Assert.That(dx, Is.InRange(.7f, 1.12f), terrain);
                else Assert.That(dx, Is.InRange(.1f, .35f), terrain);
                Assert.Greater(boss.Body.position.y, origin.y + .8f, terrain);
                Assert.That(hero.Body.position.x, Is.EqualTo(origin.x + 4.9f).Within(.01f));
                Object.DestroyImmediate(boss.gameObject);
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator CounterBreakKicksTheArtworkWithoutDisplacingTheBoss()
        {
            var boss = Spawn("오일 수확 기계");
            Assert.AreEqual(9, boss.CounterPower);
            yield return Until(() => boss.IsTelegraphing, "Opening attack");
            Hit(boss, ObjectCombatMove.Counter);
            float x = boss.Body.position.x;
            float until = Time.time + .33f, angle = 0f;
            while (Time.time < until)
            {
                yield return null;
                angle = Mathf.Max(angle, Mathf.Abs(Mathf.DeltaAngle(0, boss.SpriteRenderer.transform.localEulerAngles.z)));
            }
            Assert.Greater(angle, 7f);
            Assert.That(boss.Body.position.x, Is.EqualTo(x).Within(.03f));
            Assert.That(boss.Body.rotation, Is.EqualTo(0f).Within(.01f));
            Assert.Greater(boss.ExposureRemaining, .75f);
        }

        [UnityTest]
        public IEnumerator FortressCutsCanBeCrossedAndTheFinisherInterrupted()
        {
            var boss = Spawn("라타토스크", 3.8f);
            Assert.AreEqual(26, boss.CounterPower);
            Hit(boss, ObjectCombatMove.Normal, Mathf.CeilToInt(boss.MaxHealth * .5f));
            yield return Until(() => boss.AttackCue == "톱니바퀴 협공", "Gears");
            Hit(boss, ObjectCombatMove.Counter);
            hero.transform.position = hero.Body.position = boss.Body.position + Vector2.right;
            Physics2D.SyncTransforms();
            yield return Until(() => boss.AttackCue == "쌍검 연무", "Close sword sequence");
            yield return Until(() => boss.AttackCue == "되베기", "Second cut");
            int left = hero.CurrentHealth;
            Assert.Less(left, hero.MaxHealth);
            Assert.IsTrue(boss.IsFacingRight);
            hero.transform.position = hero.Body.position = boss.Body.position + Vector2.left;
            Physics2D.SyncTransforms();
            yield return Until(() => boss.AttackCue == "관통 돌파", "Finisher has a separate warning.");
            Assert.IsFalse(boss.IsFacingRight);
            Assert.AreEqual(left, hero.CurrentHealth);
            Hit(boss, ObjectCombatMove.Counter);
            yield return new WaitForSeconds(.72f);
            Assert.Greater(boss.ExposureRemaining, .4f);
            Assert.AreEqual(left, hero.CurrentHealth);
        }

        [UnityTest]
        public IEnumerator KarakaWarnsThroughTakeoffUntilItsDescendingStrike()
        {
            var boss = Spawn("카라카", 3.6f);
            bool hurtWhileWarning = false;
            hero.Damaged += _ => hurtWhileWarning |= boss.IsTelegraphing;
            yield return Until(() => boss.AttackCue == "도약 강습", "Takeoff");
            yield return Until(() => boss.State == ObjectBrainState.AttackActive, "Airborne");
            Assert.That(boss.TelegraphProgress, Is.InRange(.20f, .36f));
            Assert.IsFalse(boss.GuardsFront, "An airborne opponent cannot guard its front.");
            yield return new WaitForSeconds(.33f);
            Assert.Greater(boss.BodyCollider.bounds.min.y, origin.y + .45f);
            Assert.AreEqual("도약 강습", boss.AttackCue);
            Assert.AreEqual(hero.MaxHealth, hero.CurrentHealth);
            yield return Until(() => boss.IsExposed, "Landing");
            Assert.IsFalse(hurtWhileWarning);
            Assert.Less(hero.CurrentHealth, hero.MaxHealth);
        }

        private static readonly bool[] Landings = { true, false };

        [UnityTest]
        public IEnumerator BeamHoldsItsMarkDuringRecoilButDoesNotTrackAJump([ValueSource(nameof(Landings))] bool jump)
        {
            var boss = Spawn("라타토스크", -.58f);
            // 5.48 m is within the firing range but outside rear vision.
            boss.SetFacing(1f);
            yield return Until(() => boss.TelegraphPattern == ObjectAttackPattern.SniperBeam,
                "Expected the opening crosscut beam.");
            yield return null;
            var lane = boss.transform.Find("Charge warning").GetComponent<LineRenderer>();
            Vector3 originBeforeHit = lane.GetPosition(0);
            Vector3 tipBeforeHit = lane.GetPosition(1);
            Assert.IsTrue(lane.enabled);
            boss.Body.position += Vector2.left * .48f;
            if (jump) hero.Body.position += Vector2.up * 1.8f;
            Physics2D.SyncTransforms();
            yield return null;
            yield return null;
            Assert.AreEqual(originBeforeHit, lane.GetPosition(0));
            Assert.AreEqual(tipBeforeHit, lane.GetPosition(1));
            yield return Until(() => boss.IsExposed, "No opening after the beam.");
            Assert.AreEqual(jump, hero.CurrentHealth == hero.MaxHealth);
        }

        [UnityTest]
        public IEnumerator KarakaCrossesTheHeroOnlyWithAClearLanding([ValueSource(nameof(Landings))] bool clear)
        {
            if (!clear)
            {
                var floor = fixture.transform.Find("Arena").GetComponent<BoxCollider2D>();
                floor.size = new Vector2(20f, 1f);
                floor.offset = Vector2.left * 4.6f;
            }
            var boss = Spawn("카라카", 3.55f);
            Hit(boss, ObjectCombatMove.Normal, Mathf.CeilToInt(boss.MaxHealth * .5f));
            yield return Until(() => boss.IsChangingPhase, "Karaka should move before the shower.");
            yield return new WaitForSeconds(.29f);
            if (clear) Assert.Greater(boss.BodyCollider.bounds.min.y, origin.y + .19f);
            yield return Until(() => boss.IsTelegraphing, "Karaka should land and announce the shower.");
            Assert.AreEqual("검은 깃비", boss.AttackCue);
            Assert.AreEqual(clear, boss.Body.position.x > hero.Body.position.x);
            Assert.AreEqual(!clear, boss.IsFacingRight);
            Assert.That(boss.BodyCollider.bounds.min.y, Is.EqualTo(origin.y).Within(.14f));
            Assert.AreEqual(hero.MaxHealth, hero.CurrentHealth);
        }

        [UnityTest]
        public IEnumerator TheFanShowsBothSideShotsAndDropsTheLinesOnCounter()
        {
            var boss = Spawn("독 사수 포이즌");
            yield return Until(() => boss.IsTelegraphing, "Poison fan");
            yield return null;
            LineRenderer fan = null;
            foreach (var line in boss.GetComponentsInChildren<LineRenderer>())
                if (line.enabled && line.useWorldSpace && line.positionCount == 3) fan = line;
            Assert.IsTrue(fan, "Warn about both side pellets, even if one hits terrain.");
            Vector3 start = fan.GetPosition(1);
            Vector3 high = fan.GetPosition(0) - start, low = fan.GetPosition(2) - start;
            Assert.Greater(high.x, 0f);
            Assert.Greater(low.x, 0f);
            Assert.That(high.y / high.x - low.y / low.x, Is.EqualTo(.48f).Within(.01f));
            Hit(boss, ObjectCombatMove.Counter);
            yield return null;
            Assert.IsFalse(fan.enabled && fan.positionCount == 3, "No stale pellet path during the counter flash.");
            yield return new WaitForSeconds(.4f);
            Assert.IsFalse(fan.enabled, "Hide the reused line after the break pulse.");
            Assert.IsTrue(boss.IsExposed);
        }

        [UnityTest]
        public IEnumerator OneReturningBladeCanInflictAtMostOneHit()
        {
            var boss = Spawn("오일 수확 기계");
            Hit(boss, ObjectCombatMove.Normal, Mathf.CeilToInt(boss.MaxHealth * .5f));
            yield return Until(() => boss.IsTelegraphing, "Vent");
            hero.transform.position = hero.Body.position = origin + new Vector2(.7f, .83f);
            Physics2D.SyncTransforms();
            yield return Until(() => boss.AttackCue == "되돌아오는 톱날", "Saw");
            Assert.AreEqual(hero.MaxHealth, hero.CurrentHealth);
            int hits = 0;
            hero.Damaged += _ => ++hits;
            yield return Until(() => boss.State == ObjectBrainState.AttackActive, "First pass");
            yield return new WaitForSeconds(.23f);
            Assert.AreEqual(1, hits);
            yield return Until(() => boss.IsExposed, "The saw returned after immunity ended.");
            Assert.AreEqual(1, hits);
        }

        private static readonly string[] Signatures =
        {
            "오일 수확 기계|과열 분출", "카라카|검은 깃비", "블러핀|쌍폭탄",
            "속박 사벨|휘감는 뿌리", "독 사수 포이즌|독포자 낙하", "마비 사수 팔라로이드|뇌전 지대",
            "폭탄사수 탄|연쇄 폭격", "람카|그림자 협공", "스카라|창병 일제 사격",
            "도르야마|대지 파쇄", "라타토스크|톱니바퀴 협공"
        };

        [UnityTest]
        public IEnumerator HalfHealthHasAVisibleTransitionAndOneCommittedSignature(
            [ValueSource(nameof(Signatures))] string signature)
        {
            string[] parts = signature.Split('|');
            var boss = Spawn(parts[0], 2.9f);
            Assert.AreEqual(1, boss.PhaseNumber);
            Hit(boss, ObjectCombatMove.Normal, Mathf.CeilToInt(boss.MaxHealth * .5f));
            yield return Until(() => boss.IsChangingPhase, "Phase did not start.");
            Assert.AreEqual(2, boss.PhaseNumber);
            Assert.IsEmpty(boss.AttackCue);
            float started = Time.time;
            yield return Until(() => boss.IsTelegraphing, "Phase did not announce its signature.");
            Assert.That(Time.time - started, Is.InRange(.55f, .92f));
            Assert.AreEqual(parts[1], boss.AttackCue);
            Assert.IsFalse(boss.IsChangingPhase);
            float warned = Time.time;
            yield return Until(() => boss.State == ObjectBrainState.AttackActive, "Signature did not release.");
            Assert.Greater(Time.time - warned, .56f);
            Assert.AreEqual(hero.MaxHealth, hero.CurrentHealth, "A warning cannot hit.");
            Assert.IsEmpty(boss.AttackCue);
            int hits = 0;
            hero.Damaged += _ => ++hits;
            yield return Until(() => boss.State != ObjectBrainState.AttackActive, "Signature did not end.");
            Assert.AreEqual(1, hits, "A stationary hero on the marked spot must take exactly one hit.");
            Assert.AreEqual(2, boss.PhaseNumber);
        }

        [UnityTest]
        public IEnumerator EnemiesOnEitherSideTakeTurns()
        {
            var left = Spawn("경계병 캡스트", 3.65f);
            var right = Spawn("경계병 캡스트", 6.15f);
            bool sawLeft = false, sawRight = false;
            float end = Time.time + 2f;
            while (Time.time < end && !(sawLeft && sawRight))
            {
                sawLeft |= left.IsTelegraphing;
                sawRight |= right.IsTelegraphing;
                bool leftAttack = left.IsTelegraphing || left.State == ObjectBrainState.AttackActive;
                bool rightAttack = right.IsTelegraphing || right.State == ObjectBrainState.AttackActive;
                Assert.IsFalse(leftAttack && rightAttack, "Opposite sides must not commit together.");
                yield return null;
            }
            Assert.IsTrue(sawLeft && sawRight, "Both guards should get a turn.");
        }

        [UnityTest]
        public IEnumerator LauncherAirStrikeAndPlungeReturnTheGuardToTheFloor()
        {
            var guard = Spawn("요새병 드리옴", 3);
            yield return new WaitForSeconds(.3f);
            Hit(guard, ObjectCombatMove.Launcher);
            Assert.That(guard.Body.linearVelocity.y, Is.EqualTo(9f).Within(.01f));
            yield return new WaitForSeconds(.2f);
            Assert.Greater(guard.Body.position.y, origin.y + 1.5f);
            Hit(guard, ObjectCombatMove.AirStrike);
            Assert.Greater(guard.Body.linearVelocity.y, 0);
            Hit(guard, ObjectCombatMove.Plunge);
            Assert.Less(guard.Body.linearVelocity.y, -8f);
            yield return Until(() => guard.IsExposed, "The landing must create a punish window.");
            Assert.That(guard.BodyCollider.bounds.min.y, Is.EqualTo(origin.y).Within(.09f));
            Assert.IsFalse(guard.IsTelegraphing);
        }
    }
}
#endif
