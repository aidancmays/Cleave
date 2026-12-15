using NUnit.Framework;
using UnityEngine;

namespace Cleave.Tests
{
    public class SwingMathTests
    {
        [Test]
        public void ChargeIsZeroUntilTapTimeThenFillsOverChargeTime()
        {
            Assert.AreEqual(0f, SwingMath.Charge(0.1f, 0.2f, 1f), 1e-5f);
            Assert.AreEqual(0f, SwingMath.Charge(0.2f, 0.2f, 1f), 1e-5f);
            Assert.AreEqual(0.5f, SwingMath.Charge(0.7f, 0.2f, 1f), 1e-5f);
            Assert.AreEqual(1f, SwingMath.Charge(5f, 0.2f, 1f), 1e-5f);
        }

        [Test]
        public void OverchargeBuildsFromFullChargeToAutoSwing()
        {
            Assert.AreEqual(0f, SwingMath.Overcharge(1f, 0.2f, 0.8f, 2.5f), 1e-5f);
            Assert.AreEqual(0.5f, SwingMath.Overcharge(1.75f, 0.2f, 0.8f, 2.5f), 1e-5f);
            Assert.AreEqual(1f, SwingMath.Overcharge(9f, 0.2f, 0.8f, 2.5f), 1e-5f);
            Assert.AreEqual(0f, SwingMath.Overcharge(9f, 0.2f, 0.8f, 0f), 1e-5f, "no auto swing, no overcharge");
        }

        [Test]
        public void ShakeGrowsTheLongerItIsHeld()
        {
            var weapon = ScriptableObject.CreateInstance<MeleeWeapon>();
            try
            {
                Assert.AreEqual(0f, weapon.ShakeFor(weapon.TapTime * 0.5f), 1e-5f);
                float early = weapon.ShakeFor(weapon.TapTime + weapon.ChargeTime);
                float late = weapon.ShakeFor(weapon.AutoSwingTime - 0.1f);
                Assert.Greater(early, 0f);
                Assert.Greater(late, early);
                Assert.AreEqual(1f, weapon.ShakeFor(weapon.AutoSwingTime), 1e-5f);
            }
            finally
            {
                Object.DestroyImmediate(weapon);
            }
        }

        [Test]
        public void WindUpStaysInView([Values] SwingStyle style, [Values(0f, 0.5f, 1f)] float charge, [Values] bool mirrored)
        {
            // The grip, as seen from the eyes, within a 60 degree tall 16:9 view (with some margin).
            Vector3 grip = SwingMath.WindUp(style, charge, mirrored).Position;
            Assert.Greater(grip.z, 0.3f, "in front of the near plane");
            Assert.Less(Mathf.Abs(grip.y) / grip.z, Mathf.Tan(30f * Mathf.Deg2Rad) * 0.9f);
            Assert.Less(Mathf.Abs(grip.x) / grip.z, Mathf.Tan(30f * Mathf.Deg2Rad) * 16f / 9f * 0.9f);
        }

        [Test]
        public void HitFalloffShrinksEachFurtherHit()
        {
            Assert.AreEqual(1f, SwingMath.HitFalloff(0, 0.6f), 1e-5f);
            Assert.AreEqual(0.6f, SwingMath.HitFalloff(1, 0.6f), 1e-5f);
            Assert.AreEqual(0.36f, SwingMath.HitFalloff(2, 0.6f), 1e-5f);
            Assert.AreEqual(1f, SwingMath.HitFalloff(5, 1f), 1e-5f, "1 = no falloff");
            Assert.AreEqual(0f, SwingMath.HitFalloff(1, 0f), 1e-5f, "0 = only the first takes damage");
        }

        [Test]
        public void CentreFalloffHalvesEveryHalfAngle()
        {
            Assert.AreEqual(1f, SwingMath.CentreFalloff(0f, 15f), 1e-5f);
            Assert.AreEqual(0.5f, SwingMath.CentreFalloff(15f, 15f), 1e-5f);
            Assert.AreEqual(0.25f, SwingMath.CentreFalloff(30f, 15f), 1e-5f);
            Assert.AreEqual(1f, SwingMath.CentreFalloff(50f, 0f), 1e-5f, "0 = no falloff");
        }

        [Test]
        public void EdgeLeadsTheSwing([Values(SwingStyle.Slash, SwingStyle.Overhead)] SwingStyle style, [Values] bool mirrored, [Values(0.1f, 0.5f, 0.9f)] float s)
        {
            const float arc = 110f;
            Quaternion turn = SwingMath.Swing(style, s, arc, mirrored).Rotation;
            Vector3 motion = SwingMath.Direction(style, s + 0.01f, arc, mirrored) - SwingMath.Direction(style, s - 0.01f, arc, mirrored);
            Vector3 edge = turn * Vector3.right;
            Vector3 flat = turn * Vector3.forward;
            Assert.Greater(Mathf.Abs(Vector3.Dot(edge, motion.normalized)), 0.9f, "the edge faces the way it moves");
            Assert.Less(Mathf.Abs(Vector3.Dot(flat, motion.normalized)), 0.3f, "not the flat");
        }

        [Test]
        public void IdleShowsTheEdge()
        {
            var weapon = ScriptableObject.CreateInstance<MeleeWeapon>();
            try
            {
                // The edge (+X) faces back toward the eyes more than the flat (+Z) does.
                Quaternion turn = SwingMath.Idle(weapon).Rotation;
                Assert.Greater(Mathf.Abs((turn * Vector3.right).z), Mathf.Abs((turn * Vector3.forward).z));
            }
            finally
            {
                Object.DestroyImmediate(weapon);
            }
        }

        [Test]
        public void SpinTurnsFurtherAndLongerWithCharge()
        {
            var weapon = ScriptableObject.CreateInstance<MeleeWeapon>();
            try
            {
                weapon.Setup(10f, 2f, SwingStyle.Slash, SwingStyle.Spin);
                SwingSpec quick = weapon.SpecFor(0f);
                SwingSpec low = weapon.SpecFor(weapon.TapTime);
                SwingSpec full = weapon.SpecFor(weapon.TapTime + weapon.ChargeTime);
                Assert.AreEqual(0f, quick.SpinArc, "only the spin turns");
                Assert.AreEqual(SwingStyle.Spin, low.Style);
                SwingSpec half = weapon.SpecFor(weapon.TapTime + weapon.ChargeTime * 0.5f);
                Assert.AreEqual(weapon.SpinArc.x, low.SpinArc, 1e-3f);
                Assert.AreEqual(weapon.SpinArc.y, full.SpinArc, 1e-3f);
                Assert.Less(half.SpinArc, (weapon.SpinArc.x + weapon.SpinArc.y) * 0.5f, "exponential, not linear");
                Assert.Greater(half.SpinArc, low.SpinArc);
                Assert.Greater(full.Duration, low.Duration);
                Assert.AreEqual(half.Duration / half.SpinArc, full.Duration / full.SpinArc, 1e-4f, "same turning speed");
            }
            finally
            {
                Object.DestroyImmediate(weapon);
            }
        }

        [Test]
        public void SwingProgressRunsFromStartToOne()
        {
            Assert.AreEqual(-0.3f, SwingMath.SwingProgress(-0.3f, 0f), 1e-5f);
            Assert.AreEqual(1f, SwingMath.SwingProgress(-0.3f, 1f), 1e-5f);
            Assert.AreEqual(1f, SwingMath.SwingProgress(-0.3f, 3f), 1e-5f);
            Assert.Greater(SwingMath.SwingProgress(0f, 0.5f), 0.5f, "eases out: past halfway at half time");
        }

        [Test]
        public void ChargedWindUpPullsFurtherBack()
        {
            Assert.Less(SwingMath.WindUpProgress(1f), SwingMath.WindUpProgress(0f));
            Assert.Less(SwingMath.WindUpProgress(0f), 0f);
        }

        [Test]
        public void SlashSweepsRightToLeftAndMirrorsLeftToRight()
        {
            Vector3 start = SwingMath.Direction(SwingStyle.Slash, 0f, 90f, false);
            Vector3 end = SwingMath.Direction(SwingStyle.Slash, 1f, 90f, false);
            Assert.Greater(start.x, 0.5f);
            Assert.Less(end.x, -0.5f);
            Assert.Less(SwingMath.Direction(SwingStyle.Slash, 0f, 90f, true).x, -0.5f);
            Assert.AreEqual(1f, SwingMath.Direction(SwingStyle.Slash, 0.5f, 90f, false).z, 1e-4f);
        }

        [Test]
        public void OverheadSweepsFromAboveToBelow()
        {
            Assert.Greater(SwingMath.Direction(SwingStyle.Overhead, 0f, 100f, false).y, 0.5f);
            Assert.Less(SwingMath.Direction(SwingStyle.Overhead, 1f, 100f, false).y, -0.5f);
        }

        [Test]
        public void ThrustGoesStraightAndOnlyHitsWhenOut()
        {
            Assert.AreEqual(Vector3.forward, SwingMath.Direction(SwingStyle.Thrust, 0.7f, 90f, false));
            Assert.IsFalse(SwingMath.CanHit(SwingStyle.Thrust, 0.1f));
            Assert.IsTrue(SwingMath.CanHit(SwingStyle.Thrust, 0.6f));
            Assert.IsFalse(SwingMath.CanHit(SwingStyle.Slash, -0.1f));
        }

        [Test]
        public void SpecScalesWithCharge()
        {
            var weapon = ScriptableObject.CreateInstance<MeleeWeapon>();
            try
            {
                SwingSpec tap = weapon.SpecFor(0f);
                Assert.IsFalse(tap.Charged);
                Assert.AreEqual(weapon.Damage, tap.Damage, 1e-4f);
                Assert.AreEqual(weapon.StaminaCost, tap.StaminaCost, 1e-4f);
                Assert.AreEqual(weapon.QuickStyle, tap.Style);

                SwingSpec full = weapon.SpecFor(weapon.TapTime + weapon.ChargeTime);
                Assert.IsTrue(full.Charged);
                Assert.AreEqual(1f, full.Charge, 1e-4f);
                Assert.AreEqual(0f, full.Overcharge, 1e-4f);
                Assert.AreEqual(weapon.Damage * weapon.ChargedDamageMultiplier, full.Damage, 1e-3f);
                Assert.AreEqual(weapon.ChargedStaminaCost, full.StaminaCost, 1e-4f);
                Assert.AreEqual(weapon.ChargedStyle, full.Style);

                SwingSpec held = weapon.SpecFor(weapon.AutoSwingTime);
                Assert.AreEqual(1f, held.Overcharge, 1e-4f);
                Assert.AreEqual(full.Damage * (1f + weapon.OverchargeDamageBonus), held.Damage, 1e-3f);

                SwingSpec half = weapon.SpecFor(weapon.TapTime + weapon.ChargeTime * 0.5f);
                Assert.Greater(half.Damage, tap.Damage);
                Assert.Less(half.Damage, full.Damage);
            }
            finally
            {
                Object.DestroyImmediate(weapon);
            }
        }

        [Test]
        public void ChargedSwingsComeOffTheMarkFaster()
        {
            float start = SwingMath.WindUpProgress(1f);
            float quick = SwingMath.TimeToReach(start, 0.5f, 2f);
            float charged = SwingMath.TimeToReach(start, 0.5f, SwingMath.ChargedSharpness);
            Assert.Less(charged, quick);
            Assert.Less(charged, 0.3f, "a full charge reaches the middle of its arc in under a third of its time");
            // TimeToReach undoes SwingProgress.
            Assert.AreEqual(0.5f, SwingMath.SwingProgress(start, charged, SwingMath.ChargedSharpness), 1e-4f);
            Assert.AreEqual(SwingMath.SwingProgress(start, 0.4f), SwingMath.SwingProgress(start, 0.4f, 2f), 1e-6f);
        }

        [Test]
        public void ASpinSlashesInFromTheSideItTurnsAwayFrom()
        {
            // An unmirrored spin turns right to left; its blade comes in from the right.
            Vector3 blade = SwingMath.Swing(SwingStyle.Spin, 0f, 110f, false).Position;
            Assert.Greater(blade.x, 0f);
            Assert.Less(SwingMath.Swing(SwingStyle.Spin, 0f, 110f, true).Position.x, 0f);
        }

        [Test]
        public void ASpinTurnsOnlyOnceTheBladeIsInTheMiddle()
        {
            float start = SwingMath.WindUpProgress(1f);
            float sharp = SwingMath.ChargedSharpness;
            Assert.AreEqual(0f, SwingMath.SpinTurn(start, start, sharp));
            Assert.AreEqual(0f, SwingMath.SpinTurn(start, 0f, sharp));
            Assert.AreEqual(0f, SwingMath.SpinTurn(start, SwingMath.SpinHold, sharp), 1e-5f);
            Assert.Greater(SwingMath.SpinTurn(start, SwingMath.SpinHold + 0.05f, sharp), 0f);
            Assert.AreEqual(1f, SwingMath.SpinTurn(start, 1f, sharp), 1e-5f);
            float last = 0f;
            for (float s = start; s <= 1f; s += 0.05f)
            {
                float turn = SwingMath.SpinTurn(start, s, sharp);
                Assert.GreaterOrEqual(turn, last - 1e-6f, "never turns back");
                last = turn;
            }

            // In the middle of the view (straight ahead) when the turn starts, and held there through it.
            WeaponPose middle = SwingMath.Swing(SwingStyle.Spin, SwingMath.SpinHold, 110f, false);
            Assert.AreEqual(0f, middle.Position.x, 1e-4f);
            WeaponPose turning = SwingMath.Swing(SwingStyle.Spin, 0.9f, 110f, false);
            Assert.AreEqual(middle.Position, turning.Position);
            Assert.AreEqual(1f, Quaternion.Dot(middle.Rotation, turning.Rotation), 1e-5f);
        }

        [Test]
        public void DrawnReachIsTheTipsDistanceStraightAhead()
        {
            float shortBlade = SwingMath.DrawnReach(0.3f), longBlade = SwingMath.DrawnReach(1.5f);
            Assert.Greater(longBlade, shortBlade);
            // Held about 0.6 m out, the blade nearly straight ahead: reach is a little under hold + blade.
            Assert.AreEqual(0.6f + 1.5f, longBlade, 0.1f);
            Assert.AreEqual(SwingMath.DrawnReach(0f), new Vector3(0f, -0.12f, 0.6f).magnitude, 1e-3f);
        }

        // ---- The swept blade ----

        static BladeFrame Arm(float yawDegrees, float hilt = 0.4f, float tip = 2f)
        {
            Vector3 dir = Quaternion.Euler(0f, yawDegrees, 0f) * Vector3.forward;
            return new BladeFrame(Vector3.zero, dir * hilt, dir * tip);
        }

        [Test]
        public void StretchPutsTheTipAtReachAlongTheBlade()
        {
            Vector3 eye = Vector3.zero;
            Vector3 hilt = new Vector3(0.2f, -0.1f, 0.5f);
            Vector3 tip = hilt + new Vector3(0f, 0.3f, 0.4f);
            Vector3 stretched = SwingMath.StretchToReach(eye, hilt, tip, 2f);
            Assert.AreEqual(2f, Vector3.Distance(eye, stretched), 1e-4f);
            Assert.Greater(Vector3.Dot((stretched - hilt).normalized, (tip - hilt).normalized), 0.9999f, "stays on the blade's line");
        }

        [Test]
        public void StretchNeverShortensALongBlade()
        {
            Vector3 hilt = new Vector3(0f, 0f, 0.5f);
            Vector3 tip = new Vector3(0f, 0f, 3f);
            Assert.AreEqual(tip, SwingMath.StretchToReach(Vector3.zero, hilt, tip, 2f));
        }

        [Test]
        public void BetweenFollowsTheArcRoundTheEyes()
        {
            BladeFrame a = Arm(-60f), b = Arm(60f);
            BladeFrame mid = SwingMath.Between(a, b, 0.5f);
            Assert.AreEqual(2f, mid.Tip.magnitude, 1e-4f, "a chord would cut inside the swing");
            Assert.AreEqual(0f, mid.Tip.x, 1e-4f);
            Assert.AreEqual(a.Tip.x, SwingMath.Between(a, b, 0f).Tip.x, 1e-5f);
            Assert.AreEqual(b.Tip.x, SwingMath.Between(a, b, 1f).Tip.x, 1e-5f);
        }

        [Test]
        public void SweepStepsGrowWithHowFarTheBladeTurns()
        {
            Assert.AreEqual(1, SwingMath.SweepSteps(Arm(0f), Arm(0f), 0.15f));
            int small = SwingMath.SweepSteps(Arm(0f), Arm(10f), 0.15f, 4f);
            int big = SwingMath.SweepSteps(Arm(0f), Arm(90f), 0.15f, 4f);
            Assert.Greater(big, small);
            // No step turns more than the limit.
            Assert.LessOrEqual(90f / big, 4f + 1e-4f);
            // Nor moves the tip more than a radius.
            Assert.LessOrEqual(Mathf.Deg2Rad * 90f * 2f / big, 0.15f + 1e-4f);
        }

        [Test]
        public void AFastSwingDoesNotPassThroughAThinTarget()
        {
            // A 120 degree swing in one frame; a thin post 1.5 m out, dead ahead.
            BladeFrame from = Arm(-60f), to = Arm(60f);
            Vector3 post = Vector3.forward * 1.5f;
            int steps = SwingMath.SweepSteps(from, to, 0.05f, 4f);
            Assert.IsTrue(SwingMath.SweptTouches(from, to, steps, 0.05f, post, 0.02f));
            // Only the two ends, as one cast each frame would see it: missed.
            Assert.IsFalse(SwingMath.SweptTouches(from, to, 1, 0.05f, post, 0.02f));
        }

        [Test]
        public void ASwingMissesWhatIsOutOfReachOrBehindTheHilt()
        {
            BladeFrame from = Arm(-60f), to = Arm(60f);
            int steps = SwingMath.SweepSteps(from, to, 0.05f, 4f);
            Assert.IsFalse(SwingMath.SweptTouches(from, to, steps, 0.05f, Vector3.forward * 2.5f), "past the tip");
            Assert.IsFalse(SwingMath.SweptTouches(from, to, steps, 0.05f, Vector3.forward * 0.2f), "inside the hilt");
            Assert.IsFalse(SwingMath.SweptTouches(from, to, steps, 0.05f, Vector3.back * 1.5f), "behind");
        }

        [Test]
        public void ClosestOnSegmentClampsToTheEnds()
        {
            Vector3 a = Vector3.zero, b = Vector3.forward;
            Assert.AreEqual(a, SwingMath.ClosestOnSegment(new Vector3(1f, 0f, -1f), a, b));
            Assert.AreEqual(b, SwingMath.ClosestOnSegment(new Vector3(1f, 0f, 3f), a, b));
            Assert.AreEqual(new Vector3(0f, 0f, 0.5f), SwingMath.ClosestOnSegment(new Vector3(1f, 0f, 0.5f), a, b));
        }

        [Test]
        public void BladeKnockFollowsTheBladesMotion()
        {
            // Right to left: a hit dead ahead is pushed left, and a little out.
            BladeFrame before = Arm(10f), now = Arm(-10f);
            Vector3 knock = SwingMath.BladeKnock(before, now, now.Tip);
            Assert.Less(knock.x, -0.5f);
            Assert.Greater(knock.z, 0f);
            Assert.AreEqual(1f, knock.magnitude, 1e-4f);
            // A thrust (along its own length) pushes along the blade.
            BladeFrame back = new BladeFrame(Vector3.zero, Vector3.forward * 0.3f, Vector3.forward * 1.5f);
            BladeFrame out_ = new BladeFrame(Vector3.zero, Vector3.forward * 0.6f, Vector3.forward * 2f);
            Assert.Greater(SwingMath.BladeKnock(back, out_, out_.Tip).z, 0.99f);
        }
    }
}
