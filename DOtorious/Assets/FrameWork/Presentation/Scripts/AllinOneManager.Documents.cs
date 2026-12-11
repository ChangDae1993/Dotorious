using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace JYW.Game.EventPlay
{
    public partial class AllinOneManager
    {
        [Serializable]
        public sealed class SceneEventDocuments
        {
            public string sceneName;
            public EventSO[] events = Array.Empty<EventSO>();
        }

        [Serializable]
        public sealed class SceneSection
        {
            [Tooltip("이 구역으로 전환할 때 EventSO의 SceneChange에 사용할 이름")]
            public string sceneName;
            public GameObject[] enableRoots = Array.Empty<GameObject>();
            public GameObject[] disableRoots = Array.Empty<GameObject>();
        }

        [SerializeField] private SceneEventDocuments[] authoredEvents = Array.Empty<SceneEventDocuments>();
        [SerializeField] private SceneSection[] sceneSections = Array.Empty<SceneSection>();
        private string activeSection;

        public IEnumerable<EventSO> AuthoredDocuments => (authoredEvents ?? Array.Empty<SceneEventDocuments>())
            .Where(binding => binding != null).SelectMany(binding => binding.events ?? Array.Empty<EventSO>())
            .Where(document => document != null).Distinct();

        internal IEnumerable<EventSO> GetSceneEvents(Scene scene) =>
            Resources.LoadAll<EventSO>("Presentation/" + scene.name).Concat(
                (authoredEvents ?? Array.Empty<SceneEventDocuments>())
                .Where(binding => binding != null && binding.sceneName == scene.name)
                .SelectMany(binding => binding.events ?? Array.Empty<EventSO>()))
            .Where(document => document != null).Distinct();

        // Scenes without authored sections retain the normal SceneManager loading behavior.
        public bool TryEnterSceneSection(string sceneName)
        {
            var section = (sceneSections ?? Array.Empty<SceneSection>())
                .FirstOrDefault(candidate => candidate != null && candidate.sceneName == sceneName);
            if (section == null) return false;
            if (activeSection != sceneName)
            {
                activeSection = sceneName;
                StartCoroutine(EnterSceneSection(section));
            }
            return true;
        }

        private IEnumerator EnterSceneSection(SceneSection section)
        {
            // Finish the invoking event's cleanup before exposing the next gameplay section.
            yield return null;
            foreach (var root in section.disableRoots ?? Array.Empty<GameObject>()) if (root) root.SetActive(false);
            foreach (var root in section.enableRoots ?? Array.Empty<GameObject>()) if (root) root.SetActive(true);
            foreach (var cached in cachedObjects.ToArray())
                if (cached && (section.disableRoots ?? Array.Empty<GameObject>())
                    .Any(root => root && cached.transform.IsChildOf(root.transform)))
                    RemoveFromCache(cached);
            CampaignSectionEntered(section.sceneName, gameObject.scene);
        }

        partial void CampaignSectionEntered(string sceneName, Scene scene);
    }
}
