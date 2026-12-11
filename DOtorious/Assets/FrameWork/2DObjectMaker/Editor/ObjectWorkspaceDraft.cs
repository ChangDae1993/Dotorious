using UnityEngine;

namespace JYW.Game.ObjectMaker.Editor
{
    /// <summary>Only editable content participates in Undo; source identity and saved baselines do not.</summary>
    public sealed class ObjectWorkspaceDraft : ScriptableObject
    {
        public ObjectDefinitionData Data;
        public EnemyActor2D.SpecialAttackSettings SpecialAttack = new EnemyActor2D.SpecialAttackSettings();
        public EnemyActor2D.InflictedAilment Ailment = new EnemyActor2D.InflictedAilment();
    }
}
