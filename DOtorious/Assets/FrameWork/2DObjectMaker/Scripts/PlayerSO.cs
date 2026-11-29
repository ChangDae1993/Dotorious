using System;
using UnityEngine;

namespace JYW.Game.ObjectMaker
{
    [Serializable]
    public sealed class ObjectPlayerCombatTuning
    {
        [Range(0f, .2f)] public float inputBuffer = .095f;
        [Range(0f, .2f)] public float dodgeProtection = .085f;
        [Range(.1f, .4f)] public float sprintHold = .18f;
        [Min(0)] public int finisherBonus = 1;
        [Range(0f, .5f)] public float chaseDistance = .24f;
        [Min(1f)] public float acceleration = 70f;
        [Min(1f)] public float turnAcceleration = 110f;

        public ObjectPlayerCombatTuning Clone() => (ObjectPlayerCombatTuning)MemberwiseClone();

        public void Sanitize()
        {
            inputBuffer = Mathf.Clamp(inputBuffer, 0, .2f);
            dodgeProtection = Mathf.Clamp(dodgeProtection, 0, .2f);
            sprintHold = Mathf.Clamp(sprintHold, .1f, .4f);
            finisherBonus = Mathf.Max(0, finisherBonus);
            chaseDistance = Mathf.Clamp(chaseDistance, 0, .5f);
            acceleration = Mathf.Max(1, acceleration);
            turnAcceleration = Mathf.Max(1, turnAcceleration);
        }
    }

    [Serializable]
    public sealed class ObjectPlayerMotionSettings
    {
        public AnimationClip ascent;
        public AnimationClip apex;
        public AnimationClip fall;
        public AnimationClip landing;
        public AnimationClip roll;
        [Min(0f)] public float apexSpeed = 1.8f;
        [Min(0f)] public float landingSeconds = .13f;
        [Range(0f, .15f)] public float soleAdjustment;
        [Range(.5f, 1f)] public float rollHeightFraction = 1f;

        public ObjectPlayerMotionSettings Clone() => (ObjectPlayerMotionSettings)MemberwiseClone();
    }

    [CreateAssetMenu(menuName = "AllinOne/PlayerSO", fileName = "Player")]
    public sealed class PlayerSO : ObjectDefinitionSO
    {
        protected override ObjectKind? FixedKind => ObjectKind.Player;
        public ObjectPlayerSettings Controls => Data.player;
        public ObjectPlayerCombatTuning Combat => Data.player.combat;
        public ObjectPlayerMotionSettings Motion => Data.player.motion;
    }
}
