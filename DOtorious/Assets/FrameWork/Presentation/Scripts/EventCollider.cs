using UnityEngine;

namespace JYW.Game.EventPlay
{
    public class EventCollider : MonoBehaviour
    {
        [SerializeField]
        private EventSO eventSO;

        private void OnTriggerEnter(Collider other)
        {
            if (other.CompareTag("Player"))
            {
                AllinOneManager.Instance.PlayEvent(eventSO, gameObject);
            }
        }
    }
}