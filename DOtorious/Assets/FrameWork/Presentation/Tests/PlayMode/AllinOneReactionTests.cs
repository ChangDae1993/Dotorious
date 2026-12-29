using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using JYW.Game.ObjectMaker;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace JYW.Game.EventPlay.Tests
{
    public sealed class AllinOneReactionTests
    {
        private readonly List<Object> created = new List<Object>();
        private AllinOneManager manager;
        private GameObject caller, other;
        private string key;
        private EventSO originalBindings;
        private Scene loadedHost;

        [UnitySetUp]
        public IEnumerator Prepare()
        {
            // The campaign embeds its manager. Load the real host when a prior
            // test has unloaded it and the project has no separate owning scene.
            const string mainScene = "Dotorious_SB002_SB006";
            if (!AllinOneManager.Instance && string.IsNullOrEmpty(AllinOneManager.OwningSceneName) &&
                !SceneManager.GetSceneByName(mainScene).isLoaded && Application.CanStreamedLevelBeLoaded(mainScene))
            {
                yield return SceneManager.LoadSceneAsync(mainScene, LoadSceneMode.Additive);
                loadedHost = SceneManager.GetSceneByName(mainScene);
            }
            float deadline = Time.realtimeSinceStartup + 10;
            while (!(manager = AllinOneManager.Instance) && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(manager, Is.Not.Null);
            originalBindings = manager.GameplayBindings;
            key = Guid.NewGuid().ToString("N");
            caller = new GameObject("반응 호출자");
            other = new GameObject("두 번째 호출자");
            created.Add(caller);
            created.Add(other);
            if (!Object.FindAnyObjectByType<AudioListener>()) caller.AddComponent<AudioListener>();
        }

        [UnityTearDown]
        public IEnumerator Clean()
        {
            if (manager) manager.GameplayBindings = originalBindings;
            foreach (var asset in created)
                if (asset) Object.Destroy(asset);
            created.Clear();
            yield return null;
            if (loadedHost.IsValid() && loadedHost.isLoaded)
                yield return SceneManager.UnloadSceneAsync(loadedHost);
            loadedHost = default;
            manager = null;
        }

        private EventSO Cue(EventSO.EventStep step)
        {
            var cue = ScriptableObject.CreateInstance<EventSO>();
            created.Add(cue);
            cue.UseCondition = false;
            cue.ConditionSteps = new[] { step };
            return cue;
        }

        private EventSO.EventStep Add(int value)
        {
            return new EventSO.EventStep
            {
                Flags = new EventSO.EventStepFlags { IsSetGlobals = true },
                SetGlobals = new EventSO.SetValueData
                {
                    SetValues = new[]
                    {
                        new EventSO.SetValueSubData { ValueName = key, valueType = EventSO.ValueType.Int,
                            setType = EventSO.SetType.Add, intValue = value }
                    }
                }
            };
        }

        private static EventSO.EventStep Wait(float seconds, EventSO.EventStep next) => new EventSO.EventStep
        {
            Flags = new EventSO.EventStepFlags { IsWait = true, IsEventExe = true },
            Wait = new EventSO.WaitData { WaitTime = seconds },
            EventExe = new EventSO.EventExeData { UseCondition = false, ConditionSteps = new[] { next } }
        };

        private IEnumerator Until(Func<bool> predicate, string reason)
        {
            float deadline = Time.realtimeSinceStartup + 6;
            while (!predicate() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(predicate(), Is.True, reason);
        }

        [UnityTest]
        public IEnumerator ConcurrentSignalsDoNotSkipDurationsOrCancelStory()
        {
            var bindings = Cue(Add(0));
            bindings.Reactions = new[]
            {
                new EventSO.ReactionBinding { Signal = key, Cue = Cue(Wait(.11f, Add(1))), MinimumInterval = 3 },
                new EventSO.ReactionBinding { Signal = key, Cue = Cue(Add(10)) },
            };
            manager.PlayEvent(Cue(Wait(.6f, Add(1000))), caller);
            manager.EmitSignal(bindings, "unknown", caller);
            manager.EmitSignal(bindings, key, caller);
            manager.EmitSignal(bindings, key, caller);
            manager.EmitSignal(bindings, key, other);
            yield return Until(() => manager.GetGlobal<int>(key) >= 30, "Multiple authored bindings ran for the chosen signal");
            Assert.That(manager.IsEventRunning, Is.True, "Firing a reaction interrupted the foreground");
            yield return Until(() => manager.GetGlobal<int>(key) >= 32, "Independent callers passed the authored cooldown");
            Assert.That(manager.GetGlobal<int>(key), Is.EqualTo(32));
            yield return Until(() => !manager.IsEventRunning, "Foreground duration was allowed to finish");
            Assert.That(manager.GetGlobal<int>(key), Is.EqualTo(1032));
        }

        [UnityTest]
        public IEnumerator NewForegroundLeavesExistingReactionAlive()
        {
            Assert.That(manager.PlayReaction(Cue(Wait(.4f, Add(1))), caller), Is.True);
            Assert.That(manager.IsEventRunning, Is.False);
            manager.PlayEvent(Cue(Wait(.04f, Add(10))), caller);
            yield return Until(() => !manager.IsEventRunning, "Short foreground ended before the independent long reaction");
            Assert.That(manager.GetGlobal<int>(key), Is.EqualTo(10));
            yield return Until(() => manager.GetGlobal<int>(key) == 11, "Starting a foreground retained the earlier reaction");
        }

        [UnityTest]
        public IEnumerator ManagerSpawnsBothTypedDocumentsAndBindsTheirCurrentData()
        {
            var template = new GameObject("Editable Actor Template");
            created.Add(template);
            var collider = template.AddComponent<BoxCollider2D>();
            var body = template.AddComponent<Rigidbody2D>();
            body.bodyType = RigidbodyType2D.Kinematic;
            var source = template.AddComponent<ObjectActor2D>();
            var player = ScriptableObject.CreateInstance<PlayerSO>();
            var enemy = ScriptableObject.CreateInstance<EnemySO>();
            created.Add(player);
            created.Add(enemy);
            player.Data.core.maxHealth = 13;
            enemy.Data.core.maxHealth = 27;
            player.SetGeneratedPrefab(template);
            enemy.SetGeneratedPrefab(template);
            source.Configure(player, body, collider, template.transform, null, null);
            var summon = manager.Spawn(enemy, Vector3.up, caller.transform);
            var hero = manager.Spawn(player, Vector3.right, caller.transform);
            yield return null;
            Assert.That(summon.Definition, Is.SameAs(enemy));
            Assert.That(hero.Definition, Is.SameAs(player));
            Assert.That(summon.CurrentHealth, Is.EqualTo(27));
            Assert.That(hero.CurrentHealth, Is.EqualTo(13));
            Assert.That(summon.ManagedWorld, Is.SameAs(manager.Actors));
            Assert.That(hero.ManagedWorld, Is.SameAs(manager.Actors));
            Assert.That(manager.Spawn((EnemySO)null, Vector3.zero), Is.Null);
        }

        [UnityTest]
        public IEnumerator NativeEnemyDeathFiresOnceAndItsEffectOutlivesTheActor()
        {
            var template = new GameObject("Enemy Template");
            created.Add(template);
            template.AddComponent<BoxCollider2D>();
            template.AddComponent<Rigidbody2D>().bodyType = RigidbodyType2D.Kinematic;
            template.AddComponent<ObjectActor2D>();
            var enemy = ScriptableObject.CreateInstance<EnemySO>();
            created.Add(enemy);
            enemy.SetGeneratedPrefab(template);

            var particleTemplate = new GameObject("Defeat Particle");
            created.Add(particleTemplate);
            var particle = particleTemplate.AddComponent<ParticleSystem>();
            particle.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var action = Add(1);
            action.Flags.IsComponents = true;
            action.Components = new EventSO.ComponentsGroupData
            {
                IsParticleEvent = true,
                ParticleEvent = new EventSO.ParticleEventData { Prefab = particle, Lifetime = .5f }
            };
            var bindings = Cue(Add(0));
            bindings.Reactions = new[] { new EventSO.ReactionBinding { Signal = "Enemy.Death", Cue = Cue(action) } };
            manager.GameplayBindings = bindings;
            Vector3 position = new Vector3(17, 23);
            var target = manager.Spawn(enemy, position, caller.transform);
            target.ForceDeath(caller);
            target.ForceDeath(caller);
            yield return null;
            Assert.That(manager.GetGlobal<int>(key), Is.EqualTo(1));
            Assert.That(target == null, Is.True);
            var effect = GameObject.Find("Defeat Particle(Clone)");
            Assert.That(effect, Is.Not.Null, "A detached death particle must survive the native actor's destruction.");
            Assert.That(effect.transform.position, Is.EqualTo(position));
            created.Add(effect);
        }

        [UnityTest]
        public IEnumerator ReactionWorkStopsWhenItsSourceSceneUnloads()
        {
            var room = SceneManager.CreateScene("CueTest" + key);
            SceneManager.MoveGameObjectToScene(other, room);
            Assert.That(manager.PlayReaction(Cue(Wait(.32f, Add(42))), other), Is.True);
            yield return SceneManager.UnloadSceneAsync(room);
            yield return new WaitForSecondsRealtime(.42f);
            Assert.That(manager.GetGlobal<int>(key), Is.Zero);
            Assert.That(manager.PlayReaction(null, caller), Is.False);
        }

        [UnityTest]
        public IEnumerator ParticlePrefabSpawnsAtCallerAndTheNextStepWaits()
        {
            var sample = new GameObject("EditableParticleTestPrefab");
            created.Add(sample);
            var particles = sample.AddComponent<ParticleSystem>();
            particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            caller.transform.position = new Vector3(3, 4, 0);
            var step = new EventSO.EventStep
            {
                Flags = new EventSO.EventStepFlags { IsComponents = true, IsEventExe = true },
                Components = new EventSO.ComponentsGroupData
                {
                    IsParticleEvent = true,
                    ParticleEvent = new EventSO.ParticleEventData
                    { Prefab = particles, FollowCaller = true, Offset = Vector3.up, Duration = .25f, Lifetime = .7f }
                },
                EventExe = new EventSO.EventExeData { UseCondition = false, ConditionSteps = new[] { Add(1) } }
            };
            manager.PlayReaction(Cue(step), caller);
            yield return Until(() => caller.GetComponentInChildren<ParticleSystem>() != null, "Editable particle is spawned as a real particle system");
            var instance = caller.GetComponentInChildren<ParticleSystem>();
            Assert.That(instance.transform.position, Is.EqualTo(caller.transform.position + Vector3.up));
            Assert.That(manager.GetGlobal<int>(key), Is.Zero);
            Assert.That(instance.isPlaying, Is.True);
            yield return Until(() => manager.GetGlobal<int>(key) == 1, "Duration gates the following native step");
            yield return Until(() => !instance, "Authored particle lifetime retired the instance");
        }

        [UnityTest]
        public IEnumerator SoundCooldownPlaysOneVoiceFromABurstOfIdenticalRequests()
        {
            var clip = AudioClip.Create("Single impact", 44100, 1, 22050, false);
            created.Add(clip);
            var step = new EventSO.EventStep
            {
                Flags = new EventSO.EventStepFlags { IsSound = true, IsEventExe = true },
                Sound = new EventSO.SoundData
                {
                    audioClip = clip,
                    Channel = EventSO.SoundChannel.Effect,
                    MinimumInterval = .25f,
                    WaitForCompletion = true,
                    volume = 1f
                },
                EventExe = new EventSO.EventExeData { UseCondition = false, ConditionSteps = new[] { Add(1) } }
            };
            const int count = 24;
            var cue = Cue(step);
            for (int i = 0; i < count; i++)
                manager.PlayReaction(cue, caller);

            // Only the accepted voice waits for the two-second clip. Suppressed
            // requests still advance their independent sequences immediately.
            yield return Until(() => manager.GetGlobal<int>(key) > 0, "Suppressed requests should complete immediately");
            Assert.That(manager.GetGlobal<int>(key), Is.EqualTo(count - 1));
            yield return Until(() => manager.GetGlobal<int>(key) == count, "The accepted clip completed playback");
        }

        [UnityTest]
        public IEnumerator IndependentAuthoredMusicAndAmbienceSurviveOneShotAndFade()
        {
            var morning = AudioClip.Create("AuthoredMusicA", 22050, 1, 22050, false);
            var dusk = AudioClip.Create("AuthoredMusicB", 22050, 1, 22050, false);
            var pulse = AudioClip.Create("AuthoredAmbience", 22050, 1, 22050, false);
            var hit = AudioClip.Create("AuthoredOneShot", 2205, 1, 22050, false);
            created.AddRange(new Object[] { morning, dusk, pulse, hit });
            EventSO Sound(AudioClip clip, EventSO.SoundChannel channel, bool loop, float volume, float fade = 0f) => Cue(
                new EventSO.EventStep
                {
                    Flags = new EventSO.EventStepFlags { IsSound = true },
                    Sound = new EventSO.SoundData
                    { Channel = channel, audioClip = clip, isLoop = loop, volume = volume, FadeSeconds = fade }
                });
            AudioSource Source(AudioClip clip) => manager.GetComponentsInChildren<AudioSource>().FirstOrDefault(x => x.clip == clip && x.isPlaying);
            manager.PlayReaction(Sound(morning, EventSO.SoundChannel.Music, true, .7f), caller);
            manager.PlayReaction(Sound(pulse, EventSO.SoundChannel.Ambience, true, .3f), caller);
            yield return Until(() => Source(morning) && Source(pulse), "Both independent authored loop channels are active");
            manager.PlayReaction(Sound(dusk, EventSO.SoundChannel.Music, true, .5f, .2f), caller);
            manager.PlayReaction(Sound(hit, EventSO.SoundChannel.Effect, false, 1), caller);
            yield return Until(() => Source(dusk) && Source(dusk).volume > .49f && !Source(morning), "Music crossfaded to the authored volume");
            Assert.That(Source(pulse), Is.Not.Null);
            Assert.That(Source(pulse).volume, Is.EqualTo(.3f).Within(.02));
            manager.PlayReaction(Sound(null, EventSO.SoundChannel.Music, false, 0), caller);
            manager.PlayReaction(Sound(null, EventSO.SoundChannel.Ambience, false, 0), caller);
            yield return Until(() => !Source(dusk) && !Source(pulse), "A stop cue affects its authored channel");
        }
    }
}
