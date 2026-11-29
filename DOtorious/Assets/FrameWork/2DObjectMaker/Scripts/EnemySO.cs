using UnityEngine;

namespace JYW.Game.ObjectMaker
{
    [CreateAssetMenu(menuName = "AllinOne/EnemySO", fileName = "Enemy")]
    public sealed class EnemySO : ObjectDefinitionSO
    {
        protected override ObjectKind? FixedKind => ObjectKind.Monster;
        public ObjectAIProgram Behavior => Data.ai;
        public ObjectAttackSettings Attack => Data.attack;
    }
}
