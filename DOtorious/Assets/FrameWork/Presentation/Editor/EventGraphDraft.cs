using System;
using System.Collections.Generic;
using JYW.Game.EventPlay;
using UnityEngine;

// Stored in the project's Editor directory. Disconnected nodes survive closing the window
// without becoming executable branches or dependencies of the player build.
public sealed class EventGraphDraft : ScriptableObject
{
    [Serializable] public struct Placement { public string path; public Vector2 position; }
    [SerializeReference] public List<EventSO.EventStep> disconnected = new List<EventSO.EventStep>();
    public List<Placement> positions = new List<Placement>();
}
