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

    public readonly struct ObjectDamageRequest
    {
        public readonly int Amount;
        public readonly GameObject Source;
        public readonly Vector2 SourcePosition;
        public readonly float InvulnerabilitySeconds;
        public readonly float Knockback;
        public readonly ObjectDamageCause Cause;
        public readonly ObjectImpactKind Impact;

        public ObjectDamageRequest(
            int amount,
            GameObject source,
            Vector2 sourcePosition,
            float invulnerabilitySeconds,
            float knockback,
            ObjectDamageCause cause,
            ObjectImpactKind impact = ObjectImpactKind.Light)
        {
            Amount = amount;
            Source = source;
            SourcePosition = sourcePosition;
            InvulnerabilitySeconds = invulnerabilitySeconds;
            Knockback = knockback;
            Cause = cause;
            Impact = impact;
        }
    }

    public readonly struct ObjectDamageResult
    {
        public readonly ObjectDamageRequest Request;
        public readonly int AppliedDamage;
        public readonly int RemainingHealth;
        public readonly bool IsDead;
        public readonly Vector2 ContactPoint;

        public ObjectDamageResult(
            ObjectDamageRequest request,
            int appliedDamage,
            int remainingHealth,
            bool isDead,
            Vector2 contactPoint = default)
        {
            Request = request;
            AppliedDamage = appliedDamage;
            RemainingHealth = remainingHealth;
            IsDead = isDead;
            ContactPoint = contactPoint;
        }
    }

    public interface IObjectDamageable
    {
        bool TryReceiveDamage(ObjectDamageRequest request);
    }
}
