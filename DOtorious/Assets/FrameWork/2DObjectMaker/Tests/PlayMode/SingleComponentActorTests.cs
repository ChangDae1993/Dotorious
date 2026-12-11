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
