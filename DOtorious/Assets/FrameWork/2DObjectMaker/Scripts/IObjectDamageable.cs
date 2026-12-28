using UnityEngine;

namespace JYW.Game.ObjectMaker
{
    public enum ObjectDamageCause
    {
        Attack,
        Contact,
        Environment,
        Script
    }

    // Carried with the hit so a projectile still has its own impact when its owner
    // has already switched to a different attack.
    public enum ObjectImpactKind { Light, Heavy, Finisher }
    public enum ObjectCombatMove { Normal, Launcher, AirStrike, Plunge, Counter }

    public readonly struct ObjectDamageRequest
    {
        public readonly int Amount;
        public readonly GameObject Source;
        public readonly Vector2 SourcePosition;
        public readonly float InvulnerabilitySeconds;
        public readonly float Knockback;
        public readonly ObjectDamageCause Cause;
        public readonly ObjectImpactKind Impact;
        public readonly ObjectCombatMove Move;

        public ObjectDamageRequest(
            int amount,
            GameObject source,
            Vector2 sourcePosition,
            float invulnerabilitySeconds,
            float knockback,
            ObjectDamageCause cause,
            ObjectImpactKind impact = ObjectImpactKind.Light,
            ObjectCombatMove move = ObjectCombatMove.Normal)
        {
            Amount = amount;
            Source = source;
            SourcePosition = sourcePosition;
            InvulnerabilitySeconds = invulnerabilitySeconds;
            Knockback = knockback;
            Cause = cause;
            Impact = impact;
            Move = move;
        }
    }

    public readonly struct ObjectDamageResult
    {
        public readonly ObjectDamageRequest Request;
        public readonly int AppliedDamage;
        public readonly int RemainingHealth;
        public readonly bool IsDead;
        public readonly Vector2 ContactPoint;
        public readonly bool Guarded;

        public ObjectDamageResult(
            ObjectDamageRequest request,
            int appliedDamage,
            int remainingHealth,
            bool isDead,
            Vector2 contactPoint = default,
            bool guarded = false)
        {
            Request = request;
            AppliedDamage = appliedDamage;
            RemainingHealth = remainingHealth;
            IsDead = isDead;
            ContactPoint = contactPoint;
            Guarded = guarded;
        }
    }

    public interface IObjectDamageable
    {
        bool TryReceiveDamage(ObjectDamageRequest request);
    }
}
