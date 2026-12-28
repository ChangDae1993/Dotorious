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
        public IEnumerator CrossingBehindAChargeAvoidsItAndCounterStopsTheEnragedFollowUp()
        {
            var boss = Spawn("오일 수확 기계");
            Hit(boss, ObjectCombatMove.Normal, Mathf.CeilToInt(boss.MaxHealth * .5f));
            Assert.IsTrue(boss.IsEnraged);
            yield return Until(() => boss.IsTelegraphing, "First rush");
            hero.transform.position = hero.Body.position = origin + new Vector2(-.7f, .83f);
            Physics2D.SyncTransforms();
            yield return Until(() => boss.State == ObjectBrainState.AttackActive, "Committed rush");
            Assert.IsTrue(boss.IsFacingRight, "The warning cannot pivot when the hero crosses it.");
            yield return Until(() => boss.IsTelegraphing, "The second rush must have its own tell.");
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
            yield return Until(() => boss.IsTelegraphing, "Second rush");
            Assert.Less(boss.Body.position.x, endOfPass - .45f);
            Assert.Less(Time.time - opened, 1.4f, "Do not add a second long idle after the opening.");
            float warning = Time.time;
            yield return Until(() => boss.State == ObjectBrainState.AttackActive, "Second phase attack");
            Assert.Greater(Time.time - warning, .48f, "The next roll needs its own readable warning.");
            Assert.Less(Time.time - opened, 2f);
        }

        [UnityTest]
        public IEnumerator EnragedFortressBossCannotChargeAnEmptyRoom()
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
            Assert.AreEqual(ObjectAttackPattern.Charge, boss.TelegraphPattern);
            Assert.IsTrue(boss.GuardsFront);
            hero.transform.position = hero.Body.position = boss.Body.position + Vector2.left * .6f;
            Physics2D.SyncTransforms();
            yield return Until(() => boss.State == ObjectBrainState.AttackActive, "Fortress charge");
            Assert.IsFalse(boss.GuardsFront);
            yield return Until(() => boss.IsTelegraphing, "A missed charge must lead to a distinct aimed shot.");
            Assert.AreEqual(ObjectAttackPattern.SniperBeam, boss.TelegraphPattern);
            Assert.IsFalse(boss.IsFacingRight);
            Assert.AreEqual(hero.MaxHealth, hero.CurrentHealth);
        }

        [UnityTest]
        public IEnumerator PoisonHonoursTheCounterBeforeSteppingOutForAnAimedShotAndFan()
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
