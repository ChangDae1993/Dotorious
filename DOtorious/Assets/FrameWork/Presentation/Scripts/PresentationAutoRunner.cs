using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace JYW.Game.EventPlay
{
    /// <summary>
    /// 로드된 게임 씬마다 Resources/Presentation/{씬 이름}의 Condition EventSO를 감시하고,
    /// 조건을 만족한 에셋을 씬 로드 순서와 이름순으로 한 번 실행한다.
    /// None EventSO는 자동 실행하지 않으며 기존 AllinOneManager.PlayEvent 호출로만 실행한다.
    /// Presentation 씬은 AllinOneManager.Instance가 자동으로 Additive 로드한다.
    /// </summary>
    internal sealed class PresentationAutoRunner
    {
        private const string ResourceRoot = "Presentation";

        private sealed class PendingSceneEvent
        {
            public Scene Scene;
            public string SceneName;
            public EventSO Asset;
            public EventSO.EventStep CapturedStep;
            public AllinOneManager ArmedManager;
        }

        private readonly AllinOneManager manager;
        private readonly HashSet<Scene> registeredScenes = new HashSet<Scene>();
        private readonly List<PendingSceneEvent> pendingEvents = new List<PendingSceneEvent>();
        private int completedCount;

        public PresentationAutoRunner(AllinOneManager owner) => manager = owner;

        public void RemoveScene(Scene scene)
        {
            registeredScenes.Remove(scene);
            pendingEvents.RemoveAll(item => item.Scene == scene);
        }

        public void RegisterScene(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded || string.IsNullOrEmpty(scene.name) ||
                string.Equals(scene.name, AllinOneManager.OwningSceneName, StringComparison.Ordinal) ||
                !registeredScenes.Add(scene))
                return;

            string resourcePath = ResourceRoot + "/" + scene.name;
            List<EventSO> sceneEvents = Resources.LoadAll<EventSO>(resourcePath)
                .Where(asset => asset != null && asset.UseCondition)
                .OrderBy(asset => asset.name, StringComparer.Ordinal)
                .ToList();

            if (sceneEvents.Count == 0)
            {
                Debug.Log($"[Presentation] Resources/{resourcePath}에서 자동 감시할 Condition EventSO를 찾지 못했습니다. None EventSO는 PlayEvent로 호출해야 합니다.");
                return;
            }

            string[] duplicateNames = sceneEvents
                .GroupBy(asset => asset.name, StringComparer.Ordinal)
                .Where(group => group.Count() > 1)
                .Select(group => group.Key)
                .ToArray();
            if (duplicateNames.Length > 0)
                Debug.LogWarning($"[Presentation] 씬 '{scene.name}'에서 이름이 같은 EventSO도 모두 실행합니다: {string.Join(", ", duplicateNames)}");

            for (int i = 0; i < sceneEvents.Count; i++)
            {
                pendingEvents.Add(new PendingSceneEvent
                {
                    Scene = scene,
                    SceneName = scene.name,
                    Asset = sceneEvents[i]
                });
            }

            Debug.Log($"[Presentation] 씬 '{scene.name}'의 Condition EventSO {sceneEvents.Count}개를 자동 감시합니다. (Resources/{resourcePath})");

            ArmPendingEvents(manager);
        }

        public IEnumerator MonitorPendingEvents()
        {
            // 사용자 씬의 Start와 명시적 PlayEvent가 실행될 기회를 보장한다.
            yield return null;

            while (true)
            {
                if (pendingEvents.Count == 0)
                {
                    yield return null;
                    continue;
                }
                ArmPendingEvents(manager);

                // 실행 중인 다른 이벤트가 있어도 조건 충족 순간은 기억한다.
                bool managerIdle = !manager.HasRunningEvents;
                PendingSceneEvent readyEvent = null;
                EventSO.EventStep readyStep = null;
                EventSO.ConditionGroupData liveContact = null;
                for (int i = 0; i < pendingEvents.Count; i++)
                {
                    PendingSceneEvent candidate = pendingEvents[i];
                    EventSO.EventStep step = candidate.CapturedStep;
                    EventSO.ConditionGroupData matched = null;
                    if (step == null &&
                        !manager.TryGetAutoConditionSelection(candidate.Asset, manager.gameObject, out step, out matched))
                        continue;

                    bool mustKeepTouching = AllinOneManager.UsesCurrent2DContact(matched);
                    if (!mustKeepTouching)
                        candidate.CapturedStep = step;

                    // Live contacts are not queued behind another event. In
                    // particular, an earlier key press must not become eligible
                    // later merely because the player visits this collider again.
                    if (readyEvent == null && (!mustKeepTouching || managerIdle))
                    {
                        readyEvent = candidate;
                        readyStep = step;
                        liveContact = mustKeepTouching ? matched : null;
                    }
                }

                if (readyEvent == null || !managerIdle)
                {
                    yield return null;
                    continue;
                }

                // 같은 프레임에 시작된 수동 이벤트를 취소하지 않도록 한 프레임 양보한다.
                yield return null;
                if (!pendingEvents.Contains(readyEvent) || !IsManagerAvailable(manager) ||
                    (liveContact != null && !manager.IsCollisionConditionSatisfied(liveContact)) ||
                    !manager.TryPlayCapturedEventIfIdle(readyEvent.Asset, manager.gameObject, readyStep))
                    continue;

                pendingEvents.Remove(readyEvent);
                completedCount++;
                Debug.Log($"[Presentation] Condition EventSO 실행 ({completedCount}, 씬 '{readyEvent.SceneName}'): {readyEvent.Asset.name}");

                while (manager != null && manager.HasRunningEvents)
                    yield return null;

                yield return null;
            }
        }

        private void ArmPendingEvents(AllinOneManager manager)
        {
            for (int i = 0; i < pendingEvents.Count; i++)
            {
                PendingSceneEvent pending = pendingEvents[i];
                if (pending.ArmedManager == manager) continue;
                manager.ArmCollisionConditions(pending.Asset);
                pending.ArmedManager = manager;
            }
        }

        private static bool IsManagerAvailable(AllinOneManager manager)
        {
            return manager != null && manager.isActiveAndEnabled && manager.gameObject.activeInHierarchy;
        }
    }
}
