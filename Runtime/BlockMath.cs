using System.Collections.Generic;
using GameplayTags;
using Hindsight;
using UnityEngine;

namespace Cleave
{
    /// <summary>What a guard did with one hit.</summary>
    public enum BlockOutcome : byte
    {
        /// <summary>The guard wasn't up, or the hit came from behind, above or below it.</summary>
        None,
        Blocked,
        Parried,
        /// <summary>Blocked, but the stamina wasn't there: all of it came through and the guard went down.</summary>
        GuardBroken,
    }

    /// <summary>One hit after the guard: what still comes through.</summary>
    public struct BlockResult
    {
        public BlockOutcome Outcome;
        /// <summary>Damage that still comes through.</summary>
        public float Damage;
        /// <summary>Damage the guard stopped.</summary>
        public float Stopped;
        /// <summary>Stamina it cost.</summary>
        public float Stamina;
        /// <summary>Multiplies the hit's push and stagger.</summary>
        public float Knockback;

        public static BlockResult Through(float damage) => new BlockResult { Outcome = BlockOutcome.None, Damage = damage, Knockback = 1f };
    }

    /// <summary>The sums behind blocking and parrying (no state, so they can be tested).</summary>
    public static class BlockMath
    {
        /// <summary>The share for <paramref name="type"/>: the entry for the type itself or its nearest listed
        /// parent, else <paramref name="fallback"/>.</summary>
        public static float ShareFor(GameplayTag type, float fallback, IReadOnlyList<BlockProfile.TypeShare> shares)
        {
            if (type == null || shares == null) return fallback;
            int best = int.MaxValue;
            float share = fallback;
            foreach (var entry in shares)
            {
                if (entry.type == null) continue;
                int steps = StepsUp(type, entry.type);
                if (steps >= 0 && steps < best)
                {
                    best = steps;
                    share = entry.share;
                }
            }
            return share;
        }

        // How many parents up from 'tag' 'ancestor' is (0 = itself), or -1 if it isn't one.
        static int StepsUp(GameplayTag tag, GameplayTag ancestor)
        {
            for (int i = 0; tag != null && i < 32; i++, tag = tag.Parent)
                if (tag == ancestor) return i;
            return -1;
        }

        /// <summary>
        /// Does a guard held at <paramref name="eyes"/>, facing <paramref name="forward"/>, cover a hit that lands at
        /// <paramref name="point"/> and comes from <paramref name="from"/>? It has to come from within
        /// <paramref name="angle"/> degrees of the facing (across the ground) and land between
        /// <paramref name="below"/> metres under the eyes and <paramref name="above"/> metres over them.
        /// </summary>
        public static bool Covers(Vector3 eyes, Vector3 forward, Vector3 from, Vector3 point, float angle, float above, float below)
        {
            float height = point.y - eyes.y;
            if (height > above || height < -below) return false;
            Vector3 facing = Vector3.ProjectOnPlane(forward, Vector3.up);
            Vector3 toward = Vector3.ProjectOnPlane(from - eyes, Vector3.up);
            // Straight above or below (or no facing): only the height counts.
            if (facing.sqrMagnitude < 1e-6f || toward.sqrMagnitude < 1e-6f) return true;
            return Vector3.Angle(facing, toward) <= angle;
        }

        /// <summary>A block: the guard stops <paramref name="share"/> of the damage, up to the profile's cap, for
        /// stamina by the damage stopped. <paramref name="pay"/> is asked for it; false = the guard breaks.</summary>
        public static BlockResult Block(BlockProfile profile, float damage, float share, System.Func<float, bool> pay)
        {
            damage = Mathf.Max(0f, damage);
            float stopped = Mathf.Min(damage * Mathf.Clamp01(share), profile.MaxBlocked);
            float cost = Mathf.Max(profile.MinStamina, stopped * profile.StaminaPerDamage);
            if (pay != null && !pay(cost))
                return new BlockResult { Outcome = BlockOutcome.GuardBroken, Damage = damage, Knockback = 1f };
            return new BlockResult
            {
                Outcome = BlockOutcome.Blocked,
                Damage = damage - stopped,
                Stopped = stopped,
                Stamina = cost,
                Knockback = profile.BlockedKnockback,
            };
        }

        /// <summary>A parry: stops all of it up to the profile's cap (its stamina was paid when it started). Anything
        /// past the cap comes through with its full knockback; a clean parry has none.</summary>
        public static BlockResult Parry(BlockProfile profile, float damage)
        {
            damage = Mathf.Max(0f, damage);
            float stopped = Mathf.Min(damage, profile.MaxParried);
            float through = damage - stopped;
            return new BlockResult
            {
                Outcome = BlockOutcome.Parried,
                Damage = through,
                Stopped = stopped,
                Knockback = through > 0f ? 1f : 0f,
            };
        }

        /// <summary>
        /// The guard a hit meets when the defender gets the benefit of the doubt over [<paramref name="since"/>,
        /// <paramref name="now"/>] (from when it landed on the attacker's screen until it reached the defender):
        /// Parrying if a parry was in force at any moment, else Up if the guard was up (or parrying) at any moment,
        /// else <paramref name="current"/>.
        /// </summary>
        public static GuardPhase FavourDefender(History<GuardPhase> history, double since, double now, GuardPhase current)
        {
            if (history == null || history.Count == 0) return current;
            if (current == GuardPhase.Parrying || history.AnyBetween(since, now, p => p == GuardPhase.Parrying))
                return GuardPhase.Parrying;
            if (current == GuardPhase.Up || history.AnyBetween(since, now, p => p == GuardPhase.Up))
                return GuardPhase.Up;
            return current;
        }

        /// <summary>0..1 how far an attack is through its swing and recovery together (1 = done).</summary>
        public static float AttackDone(AttackPhase phase, float elapsed, float duration, float recovery)
        {
            float total = Mathf.Max(0.0001f, duration + recovery);
            switch (phase)
            {
                case AttackPhase.Swinging: return Mathf.Clamp01(elapsed / total);
                case AttackPhase.Recovering: return Mathf.Clamp01((duration + elapsed) / total);
                case AttackPhase.WindingUp: return 0f;
                default: return 1f;
            }
        }
    }
}
