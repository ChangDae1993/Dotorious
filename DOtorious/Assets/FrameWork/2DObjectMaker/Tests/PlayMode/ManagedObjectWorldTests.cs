using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace JYW.Game.ObjectMaker.Tests
{
    public sealed class ManagedObjectWorldTests
    {
        [TestCase(true)]
        [TestCase(false)]
        public void TypedAndLegacyGeneratedPlayersUseTheirConfiguredGravity(bool typed)
        {
            using var world = new ManagedObjectWorld();
            var source = typed ? ObjectDefinitionSO.CreateFor(ObjectKind.Player) : ScriptableObject.CreateInstance<ObjectDefinitionSO>();
            var player = new GameObject("Generated player");
            try
            {
                source.Data.kind = ObjectKind.Player;
                source.Data.player.gravityScale = 1.5f;
                source.Data.player.fallGravityMultiplier = 2f;
                if (!typed) source.SetGeneratedPrefab(player);
                player.SetActive(false);
                player.transform.position = new Vector3(210, 100, 0);
                var body = player.AddComponent<Rigidbody2D>();
                var collider = player.AddComponent<BoxCollider2D>();
                var sprite = player.AddComponent<SpriteRenderer>();
                var actor = player.AddComponent<ObjectActor2D>();
                player.AddComponent<ObjectAudioController2D>();
                var controller = player.AddComponent<ObjectPlayerController2D>();
                actor.Configure(source, body, collider, sprite.transform, sprite, null);
                controller.Configure(actor, body, collider, player.transform);
                player.SetActive(true);
                world.Bind(actor);
                body.linearVelocity = Vector2.up;
                world.FixedTick();
                Assert.AreEqual(1.5f, body.gravityScale);
                body.linearVelocity = Vector2.down;
                world.FixedTick();
                Assert.AreEqual(3f, body.gravityScale);
            }
            finally
            {
                Object.Destroy(player);
                Object.Destroy(source);
            }
        }

        [UnityTest]
        public IEnumerator BoundPlayerAndProjectileAdvanceOnlyOnManagerTicks()
        {
            var world = new ManagedObjectWorld();
            var source = ScriptableObject.CreateInstance<PlayerSO>();
            var player = new GameObject("PlayerSO managed actor");
            var floor = new GameObject("PlayerSO ground");
            var sound = AudioClip.Create("Managed jump", 960, 1, 48000, false);
            var oldFocus = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
#if UNITY_EDITOR
            var oldEditorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
#endif
            var keyboard = InputSystem.AddDevice<Keyboard>(); keyboard.MakeCurrent();
            try
            {
                player.SetActive(false);
                var body = player.AddComponent<Rigidbody2D>();
                var collider = player.AddComponent<BoxCollider2D>();
                var sprite = player.AddComponent<SpriteRenderer>();
                var probe = new GameObject("GroundProbe").transform;
                probe.SetParent(player.transform,false); probe.localPosition = Vector3.down * .5f;
                var actor = player.AddComponent<ObjectActor2D>();
                var controller = player.AddComponent<ObjectPlayerController2D>();
                source.Data.core.moveSpeed = 3f; source.Controls.moveRightKey = Key.RightArrow;
                source.Controls.jumpKey = Key.C; source.Controls.jumpSound.audioClip = sound;
                source.Controls.groundMask = 1 << 15;
                actor.Configure(source,body,collider,sprite.transform,sprite,null);
                controller.Configure(actor,body,collider,probe);
                player.transform.position = new Vector3(200,2,0);
                floor.layer=15;floor.transform.position = new Vector3(200,1,0);
                floor.AddComponent<BoxCollider2D>().size = new Vector2(16,1);
                player.SetActive(true); world.Bind(actor);world.Bind(actor);
                Physics2D.SyncTransforms(); yield return new WaitForFixedUpdate();

                InputSystem.QueueStateEvent(keyboard,new KeyboardState(Key.RightArrow));
                yield return null; yield return null;
                Assert.Zero(controller.MoveInput,"An adopted actor cannot read keys between manager ticks");
                world.Tick();world.FixedTick();
                Assert.IsTrue(keyboard.rightArrowKey.isPressed,"Native key report");
                Assert.Greater(controller.MoveInput,0,"Managed input sample");Assert.Greater(body.linearVelocity.x,0,"Managed physics velocity");
                Assert.AreSame(source,actor.Definition);

                int jumps=0,throws=0;
                world.Jumped+=owner=>{ Assert.AreSame(actor,owner);jumps++; };
                world.ProjectileThrown+=owner=>{ Assert.AreSame(actor,owner);throws++; };
                Assert.IsTrue(controller.TryJump()); Assert.AreEqual(1,jumps);
                Assert.Zero(actor.AudioController.OneShotPlayCount,"Managed jump must dispatch through its EventSO");
                var attack=new ObjectPlayerAttack { projectileSpeed=5,projectileLifetime=2,projectileRadius=.04f };
                var shot=ObjectPlayerProjectile2D.Spawn(actor,attack,new Vector2(201,3),1);
                Assert.AreEqual(1,throws);
                float start=shot.transform.position.x;
                yield return new WaitForFixedUpdate(); yield return new WaitForFixedUpdate();
                Assert.AreEqual(start,shot.transform.position.x);
                world.FixedTick(); Assert.Greater(shot.transform.position.x,start);
            }
            finally
            {
                world.Dispose(); if(keyboard.added) InputSystem.RemoveDevice(keyboard);
                InputSystem.settings.backgroundBehavior = oldFocus;
#if UNITY_EDITOR
                InputSystem.settings.editorInputBehaviorInPlayMode = oldEditorInput;
#endif
                Object.Destroy(player);Object.Destroy(floor);Object.Destroy(source);Object.Destroy(sound);
            }
        }
    }
}
