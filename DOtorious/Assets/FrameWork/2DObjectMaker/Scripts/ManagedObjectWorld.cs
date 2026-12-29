using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace JYW.Game.ObjectMaker
{
    /// <summary>Event bindings and legacy object execution for one AllinOneManager.</summary>
    public sealed class ManagedObjectWorld : IDisposable
    {
        private sealed class Binding
        {
            public ObjectActor2D actor;
            public ObjectPlayerController2D player;
            public ObjectMonsterBrain2D enemy;
        }

        private readonly HashSet<string> sceneSpawnKeys = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<Binding> actors = new List<Binding>();
        private readonly List<ObjectPlayerProjectile2D> playerProjectiles = new List<ObjectPlayerProjectile2D>();
        private readonly List<ObjectProjectile2D> enemyProjectiles = new List<ObjectProjectile2D>();
        private readonly List<ObjectSkillVisual2D> visuals = new List<ObjectSkillVisual2D>();
        public event Action<ObjectActor2D> Jumped;
        public event Action<ObjectActor2D> ActorDied;
        public event Action<ObjectActor2D> ProjectileThrown;

        public void ManageSceneSpawns() => ObjectMakerAutoRunner.TransferTo(this, sceneSpawnKeys);
        public void RegisterScene(Scene scene) => ObjectMakerAutoRunner.RegisterScene(scene, sceneSpawnKeys, this);
        public void UnregisterScene(Scene scene)
        {
            string prefix = scene.handle + ":";
            sceneSpawnKeys.RemoveWhere(key => key.StartsWith(prefix, StringComparison.Ordinal));
        }

        public void Bind(ObjectActor2D actor)
        {
            if (!actor || actor.ManagedWorld == this) return;
            if (actor.ManagedWorld != null) throw new InvalidOperationException("The actor already belongs to another AllinOneManager.");
            actor.ManagedWorld = this;
            actors.Add(new Binding { actor = actor, player = actor.GetComponent<ObjectPlayerController2D>(), enemy = actor.GetComponent<ObjectMonsterBrain2D>() });
            var audio = actor.GetComponent<ObjectAudioController2D>();
            if (audio) audio.TakeOwnership(actor);
        }

        internal void Death(ObjectActor2D actor) => ActorDied?.Invoke(actor);
        internal void Jump(ObjectActor2D actor) => Jumped?.Invoke(actor);
        internal void Thrown(ObjectActor2D actor) => ProjectileThrown?.Invoke(actor);
        internal void Track(ObjectActor2D actor, ObjectPlayerProjectile2D shot)
        {
            shot.ManagedWorld = this;
            playerProjectiles.Add(shot);
            ProjectileThrown?.Invoke(actor);
        }
        internal void Track(ObjectProjectile2D shot) { shot.ManagedWorld = this; enemyProjectiles.Add(shot); }
        internal void Track(ObjectSkillVisual2D visual)
        {
            if (!visual || visual.ManagedWorld == this) return;
            visual.ManagedWorld = this;
            visuals.Add(visual);
        }

        public void Tick()
        {
            for (int i = actors.Count - 1; i >= 0; i--)
            {
                var binding = actors[i];
                if (!binding.actor) { actors.RemoveAt(i); continue; }
                // Standalone prefab components advance their own lifetime and controls.
                if (binding.actor.isActiveAndEnabled && !binding.actor.UsesPrefabData) binding.actor.TickManagedBlink();
                if (binding.player && binding.player.isActiveAndEnabled) binding.player.Tick();
                if (binding.enemy && binding.enemy.isActiveAndEnabled) binding.enemy.Tick();
            }
            for (int i = enemyProjectiles.Count - 1; i >= 0; i--)
            {
                var shot = enemyProjectiles[i];
                if (!shot) enemyProjectiles.RemoveAt(i);
                else if (shot.isActiveAndEnabled) shot.Tick();
            }
            for (int i = visuals.Count - 1; i >= 0; i--)
            {
                var visual = visuals[i];
                if (!visual) visuals.RemoveAt(i);
                else if (visual.isActiveAndEnabled) visual.Tick();
            }
        }

        public void FixedTick()
        {
            for (int i = actors.Count - 1; i >= 0; i--)
            {
                var binding = actors[i];
                if (!binding.actor) continue;
                if (binding.player && binding.player.isActiveAndEnabled) binding.player.PhysicsTick();
                if (binding.enemy && binding.enemy.isActiveAndEnabled) binding.enemy.PhysicsTick();
            }
            for (int i = playerProjectiles.Count - 1; i >= 0; i--)
            {
                var shot = playerProjectiles[i];
                if (!shot) playerProjectiles.RemoveAt(i);
                else if (shot.isActiveAndEnabled) shot.PhysicsTick();
            }
        }

        internal void Contact(ObjectMonsterBrain2D enemy, Collider2D other) => enemy.ApplyContact(other);
        internal void Contact(ObjectProjectile2D projectile, Collider2D other) => projectile.ApplyContact(other);

        public void Dispose()
        {
            foreach (var entry in actors) if (entry.actor && entry.actor.ManagedWorld == this) entry.actor.ManagedWorld = null;
            foreach (var shot in enemyProjectiles) if (shot) UnityEngine.Object.Destroy(shot.gameObject);
            foreach (var shot in playerProjectiles) if (shot) UnityEngine.Object.Destroy(shot.gameObject);
            foreach (var visual in visuals) if (visual) UnityEngine.Object.Destroy(visual.gameObject);
            ObjectMakerAutoRunner.Release(this, sceneSpawnKeys);
            sceneSpawnKeys.Clear();
            actors.Clear(); playerProjectiles.Clear(); enemyProjectiles.Clear(); visuals.Clear();
            Jumped = null; ProjectileThrown = null; ActorDied = null;
        }
    }
}
