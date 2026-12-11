#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace JYW.Game.ObjectMaker.Tests
{
    // Uses clones of the shipped prefabs in a clear lane; never writes user assets.
    public sealed class ActorBodyCollisionTests : InputTestFixture
    {
        private readonly List<GameObject> cleanup = new List<GameObject>();
        private readonly Vector2 origin = new Vector2(6000, 3000);
        private Keyboard keyboard;
        private PlayerActor2D player;
        private EnemyActor2D enemy;
        private BoxCollider2D ground;

        [SetUp] public void CreateInput()
        {
            Time.timeScale = 1;
            keyboard = InputSystem.AddDevice<Keyboard>();
            keyboard.MakeCurrent();
            bool hasListener = false;
            foreach (var listener in Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None))
                hasListener |= listener.isActiveAndEnabled;
            if (!hasListener)
            {
                var camera = new GameObject("Actor collision test camera"); cleanup.Add(camera);
                camera.AddComponent<Camera>(); camera.AddComponent<AudioListener>();
            }
        }

        [TearDown] public void Cleanup()
        {
            for (int i = cleanup.Count - 1; i >= 0; i--) if (cleanup[i]) Object.DestroyImmediate(cleanup[i]);
            cleanup.Clear();
            Time.timeScale = 1;
        }

        private void SpawnAuthoredPair(bool playerFirst = false, bool disableEnemyBeforePlayer = false)
        {
            var floor = new GameObject("Actor collision test floor"); cleanup.Add(floor);
            floor.layer = 15; floor.transform.position = origin + Vector2.down * .5f;
            ground = floor.AddComponent<BoxCollider2D>(); ground.size = new Vector2(30, 1);
            var playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Player/AcornPlayer.prefab");
            var enemyPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Enemies/오일 수확 기계.prefab");
            Assert.IsNotNull(playerPrefab); Assert.IsNotNull(enemyPrefab);
            GameObject playerObject = null;
            if (playerFirst) { playerObject = Object.Instantiate(playerPrefab, origin + Vector2.up * 5, Quaternion.identity); cleanup.Add(playerObject); }
            var enemyObject = Object.Instantiate(enemyPrefab, origin, Quaternion.identity); cleanup.Add(enemyObject);
            if (disableEnemyBeforePlayer) enemyObject.GetComponent<EnemyActor2D>().enabled = false;
            if (!playerFirst) { playerObject = Object.Instantiate(playerPrefab, origin + Vector2.up * 5, Quaternion.identity); cleanup.Add(playerObject); }
            enemy = enemyObject.GetComponent<EnemyActor2D>(); player = playerObject.GetComponent<PlayerActor2D>();
            Assert.IsNotNull(enemy); Assert.IsNotNull(player);
            Physics2D.SyncTransforms();
            enemy.Body.position = origin + Vector2.up * (enemy.BodyCollider.bounds.extents.y + .02f);
            player.Body.position = origin + Vector2.up * (player.BodyCollider.bounds.extents.y + .02f);
            enemy.Body.linearVelocity = player.Body.linearVelocity = Vector2.zero;
            // Keep the actual enemy body and collider simulated; stop only its AI component.
            enemy.enabled = false;
            Assert.IsTrue(enemy.Body.simulated); Assert.IsTrue(enemy.BodyCollider.enabled);
            Assert.IsFalse(enemy.BodyCollider.isTrigger);
            Physics2D.SyncTransforms();
        }

        private string ContactState()
        {
            player.RefreshGrounded();
            return $"playerFoot={player.BodyCollider.bounds.min.y - origin.y:F3} " +
                $"enemyTop={enemy.BodyCollider.bounds.max.y - origin.y:F3} " +
                $"vy={player.Body.linearVelocity.y:F3} grounded={player.IsGrounded} " +
                $"bodyContact={player.BodyCollider.IsTouching(enemy.BodyCollider)} " +
                $"ignored={Physics2D.GetIgnoreCollision(player.BodyCollider, enemy.BodyCollider)}";
        }

        [UnityTest] public IEnumerator FallingPlayerMustPassEnemyBodyAndLandOnTerrain()
        {
            SpawnAuthoredPair();
            player.Body.position = new Vector2(enemy.Body.position.x,
                enemy.BodyCollider.bounds.max.y + player.BodyCollider.bounds.extents.y + 1.5f);
            Physics2D.SyncTransforms();
            for (int frame = 0; frame < 90; frame++)
            {
                yield return new WaitForFixedUpdate();
                if (frame == 24 || frame == 49 || frame == 89) Debug.Log("ACTOR_BODY_FALL " + ContactState());
            }
            string state = ContactState();
            Assert.That(player.BodyCollider.bounds.min.y, Is.EqualTo(ground.bounds.max.y).Within(.08f),
                "Enemy bodies must not become a platform that suspends the player. " + state);
            Assert.IsTrue(player.IsGrounded, "After passing the enemy, the player must land on real terrain. " + state);
            Assert.IsTrue(player.TryJump(), "Landing on terrain must still allow the normal jump.");
            yield return new WaitForSeconds(.15f);
            Assert.Greater(player.BodyCollider.bounds.min.y, ground.bounds.max.y + .1f);
        }

        [UnityTest] public IEnumerator ArrowMovementPassesEnemyButStopsAtSolidWall()
        {
            SpawnAuthoredPair();
            float separation = player.BodyCollider.bounds.extents.x + enemy.BodyCollider.bounds.extents.x + .8f;
            player.Body.position += Vector2.left * separation;
            var wallObject = new GameObject("Real terrain wall"); cleanup.Add(wallObject);
            wallObject.layer = 15; wallObject.transform.position = origin + new Vector2(5, 2);
            var wall = wallObject.AddComponent<BoxCollider2D>(); wall.size = new Vector2(.3f, 4);
            Physics2D.SyncTransforms();
            yield return new WaitForSeconds(.12f);
            Press(keyboard.rightArrowKey);
            yield return new WaitForSeconds(1.1f);
            float passedBy = player.BodyCollider.bounds.min.x - enemy.BodyCollider.bounds.max.x;
            Debug.Log("ACTOR_BODY_SIDE separation=" + passedBy.ToString("F3") + " " + ContactState());
            Assert.Greater(passedBy, .05f, "The player's horizontal path must pass the enemy's physical body.");
            yield return new WaitForSeconds(1.2f);
            Release(keyboard.rightArrowKey); yield return null;
            Assert.LessOrEqual(player.BodyCollider.bounds.max.x, wall.bounds.min.x + .06f,
                "Ignoring enemy bodies must not ignore authored terrain walls.");
            Assert.Greater(player.BodyCollider.bounds.max.x, wall.bounds.min.x - .15f,
                "The player must reach the wall instead of remaining blocked elsewhere.");
            Assert.IsTrue(player.IsGrounded);
        }

        [UnityTest] public IEnumerator NonBlockingEnemyStillReceivesMeleeAndInflictsTimedContactDamage()
        {
            SpawnAuthoredPair();
            player.Body.position += Vector2.left * 1.15f;
            player.SetFacing(1);
            Physics2D.SyncTransforms();
            yield return new WaitForSeconds(.12f);
            int enemyHealth = enemy.CurrentHealth;
            Press(keyboard.zKey); yield return new WaitForSeconds(.04f); Release(keyboard.zKey);
            yield return new WaitForSeconds(.45f);
            Assert.Less(enemy.CurrentHealth, enemyHealth, "A keyboard Z strike must still hit the real enemy collider.");

            // SG001 has contactDamage=0. Configure only this instance to exercise the shared contact policy.
            enemy.Data.ai.rules.Clear(); enemy.Data.ai.useLegacyTuning = false;
            enemy.specialAttack.enabled = false;
            enemy.Data.attack.contactDamage = 1;
            enemy.Data.attack.contactKnockback = 0;
            enemy.Data.attack.targetInvulnerabilitySeconds = .3f;
            player.Data.core.defense = 0; player.Data.hit.knockback = 0;
            enemy.enabled = true;
            player.Body.position = new Vector2(enemy.Body.position.x,
                ground.bounds.max.y + player.BodyCollider.bounds.extents.y + .02f);
            player.Body.linearVelocity = Vector2.zero;
            Physics2D.SyncTransforms();
            int health = player.CurrentHealth;
            yield return new WaitForSeconds(.1f);
            Assert.AreEqual(health - 1, player.CurrentHealth, "Overlapping nonblocking bodies must still inflict configured contact damage.");
            yield return new WaitForSeconds(.05f);
            Assert.AreEqual(health - 1, player.CurrentHealth, "Contact damage must respect invulnerability rather than firing every frame.");
            yield return new WaitForSeconds(.3f);
            Assert.AreEqual(health - 2, player.CurrentHealth, "Sustained overlap may damage again only after invulnerability expires.");
        }

        [UnityTest] public IEnumerator EnemySpawnedAfterPlayerAndReenabledBodiesRemainNonBlocking()
        {
            SpawnAuthoredPair(playerFirst: true);
            Assert.IsTrue(Physics2D.GetIgnoreCollision(player.BodyCollider, enemy.BodyCollider), "New enemies must configure existing players before the first physics step.");
            enemy.BodyCollider.enabled = false;
            yield return new WaitForFixedUpdate();
            enemy.BodyCollider.enabled = true;
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(Physics2D.GetIgnoreCollision(player.BodyCollider, enemy.BodyCollider), "Enabling a collider must restore the pair policy.");
            enemy.gameObject.SetActive(false);
            yield return new WaitForFixedUpdate();
            enemy.gameObject.SetActive(true);
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(Physics2D.GetIgnoreCollision(player.BodyCollider, enemy.BodyCollider), "A pooled enemy with disabled AI still has a nonblocking body.");
            player.gameObject.SetActive(false);
            yield return new WaitForFixedUpdate();
            player.gameObject.SetActive(true);
            Assert.IsTrue(Physics2D.GetIgnoreCollision(player.BodyCollider, enemy.BodyCollider), "Reenabled player bodies must restore the pair immediately.");
            player.Body.position = new Vector2(enemy.Body.position.x,
                enemy.BodyCollider.bounds.max.y + player.BodyCollider.bounds.extents.y + 1.5f);
            player.Body.linearVelocity = Vector2.zero;
            Physics2D.SyncTransforms();
            yield return new WaitForSeconds(1.5f);
            Assert.That(player.BodyCollider.bounds.min.y, Is.EqualTo(ground.bounds.max.y).Within(.08f), ContactState());
            Assert.IsTrue(player.IsGrounded);
            Assert.IsFalse(Physics2D.GetIgnoreCollision(player.BodyCollider, ground));
        }

        [UnityTest] public IEnumerator PlayerSpawnedAfterDisabledEnemyFallsToRealGround()
        {
            SpawnAuthoredPair(disableEnemyBeforePlayer: true);
            Assert.IsTrue(Physics2D.GetIgnoreCollision(player.BodyCollider, enemy.BodyCollider), "Component-disabled enemies remain physical bodies and must be covered on player spawn.");
            player.Data.player.groundMask = ~0;
            player.Body.position = new Vector2(enemy.Body.position.x,
                enemy.BodyCollider.bounds.max.y + player.BodyCollider.bounds.extents.y + 1.5f);
            player.Body.linearVelocity = Vector2.zero;
            Physics2D.SyncTransforms();
            yield return new WaitForSeconds(1.5f);
            Assert.That(player.BodyCollider.bounds.min.y, Is.EqualTo(ground.bounds.max.y).Within(.08f), ContactState());
            Assert.IsTrue(player.IsGrounded, "An all-layer ground mask must still use terrain instead of the enemy body.");
        }
    }
}
#endif
