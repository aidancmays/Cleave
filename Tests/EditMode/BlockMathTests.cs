using GameplayTags;
using NUnit.Framework;
using UnityEngine;

namespace Cleave.Tests
{
    public class BlockMathTests
    {
        static BlockProfile Profile(float share, float maxBlocked, float maxParried)
        {
            var profile = ScriptableObject.CreateInstance<BlockProfile>();
            profile.Setup(share, maxBlocked, 0.2f, maxParried, 0.2f, 60f, 0.8f);
            return profile;
        }

        [Test]
        public void BlockStopsItsShareUpToTheCapAndPaysForWhatItStops()
        {
            var profile = Profile(0.5f, 10f, 30f);
            try
            {
                float paid = 0f;
                var small = BlockMath.Block(profile, 8f, 0.5f, cost => { paid = cost; return true; });
                Assert.AreEqual(BlockOutcome.Blocked, small.Outcome);
                Assert.AreEqual(4f, small.Damage, 1e-4f);
                Assert.AreEqual(4f * profile.StaminaPerDamage, paid, 1e-4f);
                Assert.AreEqual(profile.BlockedKnockback, small.Knockback, 1e-4f, "blocked hits keep their knockback");

                var huge = BlockMath.Block(profile, 1000f, 0.5f, _ => true);
                Assert.AreEqual(10f, huge.Stopped, 1e-4f, "capped");
                Assert.AreEqual(990f, huge.Damage, 1e-4f, "the rest comes through (a one-shot still kills)");
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void BlockWithoutStaminaBreaksTheGuard()
        {
            var profile = Profile(0.9f, 40f, 30f);
            try
            {
                var result = BlockMath.Block(profile, 20f, 0.9f, _ => false);
                Assert.AreEqual(BlockOutcome.GuardBroken, result.Outcome);
                Assert.AreEqual(20f, result.Damage, 1e-4f);
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void ParryStopsEverythingUpToItsCap()
        {
            var profile = Profile(0.2f, 5f, 30f);
            try
            {
                var clean = BlockMath.Parry(profile, 24f);
                Assert.AreEqual(0f, clean.Damage, 1e-4f);
                Assert.AreEqual(0f, clean.Knockback, 1e-4f, "a clean parry isn't pushed");

                var reaper = BlockMath.Parry(profile, 1000f);
                Assert.AreEqual(970f, reaper.Damage, 1e-4f);
                Assert.AreEqual(1f, reaper.Knockback, 1e-4f);
            }
            finally
            {
                Object.DestroyImmediate(profile);
            }
        }

        [Test]
        public void ShareComesFromTheNearestListedDamageType()
        {
            var damage = ScriptableObject.CreateInstance<GameplayTag>();
            var slash = ScriptableObject.CreateInstance<GameplayTag>();
            var blunt = ScriptableObject.CreateInstance<GameplayTag>();
            var profile = Profile(0.6f, 20f, 30f);
            try
            {
                SetParent(slash, damage);
                SetParent(blunt, damage);
                profile.SetTypeShares(
                    new BlockProfile.TypeShare { type = damage, share = 0.5f },
                    new BlockProfile.TypeShare { type = slash, share = 0.9f });
                Assert.AreEqual(0.9f, profile.ShareFor(slash), 1e-4f, "its own entry");
                Assert.AreEqual(0.5f, profile.ShareFor(blunt), 1e-4f, "its parent's entry");
                Assert.AreEqual(0.6f, profile.ShareFor(null), 1e-4f, "untyped: Blocked Share");
            }
            finally
            {
                Object.DestroyImmediate(profile);
                Object.DestroyImmediate(damage);
                Object.DestroyImmediate(slash);
                Object.DestroyImmediate(blunt);
            }
        }

        static void SetParent(GameplayTag tag, GameplayTag parent)
        {
            var field = typeof(GameplayTag).GetField("parent", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            field.SetValue(tag, parent);
        }

        [Test]
        public void GuardCoversOnlyInFrontAndAtItsHeight()
        {
            Vector3 eyes = new Vector3(0f, 1.6f, 0f);
            Vector3 forward = Vector3.forward;
            Vector3 chest = new Vector3(0f, 1.2f, 0f);
            Assert.IsTrue(BlockMath.Covers(eyes, forward, new Vector3(0f, 1f, 2f), chest, 60f, 0.4f, 0.8f), "in front, chest high");
            Assert.IsTrue(BlockMath.Covers(eyes, forward, new Vector3(1f, 1f, 2f), chest, 60f, 0.4f, 0.8f), "a little to the side");
            Assert.IsFalse(BlockMath.Covers(eyes, forward, new Vector3(0f, 1f, -2f), chest, 60f, 0.4f, 0.8f), "from behind");
            Assert.IsFalse(BlockMath.Covers(eyes, forward, new Vector3(2f, 1f, 0f), chest, 60f, 0.4f, 0.8f), "from the side");
            Vector3 feet = new Vector3(0f, 0.2f, 0.3f);
            Assert.IsFalse(BlockMath.Covers(eyes, forward, new Vector3(0f, 0.2f, 2f), feet, 60f, 0.4f, 0.8f), "at the feet, standing");
            Vector3 crouched = new Vector3(0f, 0.98f, 0f);
            Assert.IsTrue(BlockMath.Covers(crouched, forward, new Vector3(0f, 0.2f, 2f), feet, 60f, 0.4f, 0.8f), "at the feet, crouched");
        }

        [Test]
        public void AttackIsDoneThroughSwingAndRecovery()
        {
            Assert.AreEqual(1f, BlockMath.AttackDone(AttackPhase.Idle, 0f, 0.3f, 0.2f), 1e-4f);
            Assert.AreEqual(0f, BlockMath.AttackDone(AttackPhase.WindingUp, 5f, 0.3f, 0.2f), 1e-4f);
            Assert.AreEqual(0.3f, BlockMath.AttackDone(AttackPhase.Swinging, 0.15f, 0.3f, 0.2f), 1e-4f);
            Assert.AreEqual(0.8f, BlockMath.AttackDone(AttackPhase.Recovering, 0.1f, 0.3f, 0.2f), 1e-4f);
        }
    }
}
