using UnityEngine;

namespace Cleave
{
    /// <summary>A place and turn for the floating weapon, relative to the eyes.</summary>
    public struct WeaponPose
    {
        public Vector3 Position;
        public Quaternion Rotation;

        public WeaponPose(Vector3 position, Quaternion rotation)
        {
            Position = position;
            Rotation = rotation;
        }

        public static WeaponPose Lerp(WeaponPose a, WeaponPose b, float t) =>
            new WeaponPose(Vector3.LerpUnclamped(a.Position, b.Position, t), Quaternion.SlerpUnclamped(a.Rotation, b.Rotation, t));
    }

    /// <summary>The floating weapon's blade at one moment, in world space: the eyes it swings from, and the line
    /// from hilt to tip that hits things.</summary>
    public struct BladeFrame
    {
        public Vector3 Eye;
        public Vector3 Hilt;
        public Vector3 Tip;

        public BladeFrame(Vector3 eye, Vector3 hilt, Vector3 tip)
        {
            Eye = eye;
            Hilt = hilt;
            Tip = tip;
        }

        public float Length => Vector3.Distance(Hilt, Tip);
    }

    /// <summary>
    /// The numbers behind a swing: how charged a hold is, which way the swing points as it goes, and where the floating
    /// weapon is. Progress <c>s</c> runs 0..1 across the part of the swing that can hit; below 0 is wound back
    /// behind its start (winding up a charge), so a charged swing begins further back than a quick one.
    /// </summary>
    public static class SwingMath
    {
        /// <summary>How far back (in progress) the wind-up starts a swing, at no charge and at full charge.</summary>
        public const float WindUpBack = 0.15f;
        public const float ChargedWindUpBack = 0.35f;

        /// <summary>0..1 how full the charge is after holding for <paramref name="held"/> seconds.</summary>
        public static float Charge(float held, float tapTime, float chargeTime) =>
            Mathf.Clamp01((held - tapTime) / Mathf.Max(0.0001f, chargeTime));

        /// <summary>0..1 how far a hold has gone past full charge toward <paramref name="autoSwingTime"/> (0 when there
        /// is no auto swing, or it comes before full charge).</summary>
        public static float Overcharge(float held, float tapTime, float chargeTime, float autoSwingTime)
        {
            float full = tapTime + chargeTime;
            if (autoSwingTime <= full) return 0f;
            return Mathf.Clamp01((held - full) / (autoSwingTime - full));
        }

        /// <summary>Where (in progress) a swing starts after winding up to <paramref name="charge"/>.</summary>
        public static float WindUpProgress(float charge) => -Mathf.Lerp(WindUpBack, ChargedWindUpBack, Mathf.Clamp01(charge));

        /// <summary>Progress through a swing that started at <paramref name="start"/>, <paramref name="t"/> 0..1 of its time.
        /// Eases out: fast off the mark, slowing into the follow-through.</summary>
        public static float SwingProgress(float start, float t) => SwingProgress(start, t, 2f);

        /// <summary>The same, easing out to the power <paramref name="sharpness"/>: higher comes off the mark faster
        /// (charged swings use <see cref="ChargedSharpness"/>, so the blow lands soon after the release).</summary>
        public static float SwingProgress(float start, float t, float sharpness)
        {
            t = Mathf.Clamp01(t);
            float eased = 1f - Mathf.Pow(1f - t, Mathf.Max(1f, sharpness));
            return Mathf.LerpUnclamped(start, 1f, eased);
        }

        /// <summary>How sharply a charged swing eases out (quick swings use 2).</summary>
        public const float ChargedSharpness = 3.5f;

        /// <summary>0..1 of a swing's time at which it reaches progress <paramref name="s"/> (the inverse of
        /// SwingProgress).</summary>
        public static float TimeToReach(float start, float s, float sharpness)
        {
            if (s <= start) return 0f;
            if (s >= 1f) return 1f;
            float eased = (s - start) / (1f - start);
            return 1f - Mathf.Pow(1f - eased, 1f / Mathf.Max(1f, sharpness));
        }

        /// <summary>The turn from straight ahead to where the swing points at progress <paramref name="s"/>.
        /// Mirrored slashes go left to right instead of right to left.</summary>
        public static Quaternion Sweep(SwingStyle style, float s, float arc, bool mirrored)
        {
            switch (style)
            {
                case SwingStyle.Slash:
                    float yaw = Mathf.LerpUnclamped(arc * 0.5f, -arc * 0.5f, s);
                    return Quaternion.AngleAxis(mirrored ? -yaw : yaw, Vector3.up);
                case SwingStyle.Overhead:
                    // Negative pitch is up: from over the head down past straight ahead.
                    float pitch = Mathf.LerpUnclamped(-arc * 0.55f, arc * 0.45f, s);
                    return Quaternion.AngleAxis(pitch, Vector3.right);
                default:
                    return Quaternion.identity;
            }
        }

        /// <summary>The direction a swing points at progress <paramref name="s"/>, in the eyes' space.</summary>
        public static Vector3 Direction(SwingStyle style, float s, float arc, bool mirrored) =>
            Sweep(style, s, arc, mirrored) * Vector3.forward;

        /// <summary>How far a thrust is pushed out, 0..1, at progress <paramref name="s"/>.</summary>
        public static float ThrustExtension(float s) => Mathf.Clamp(s, -0.5f, 1f);

        /// <summary>Progress at which a swing's blade crosses the middle of the view (straight ahead).</summary>
        public static float CentreProgress(SwingStyle style)
        {
            switch (style)
            {
                case SwingStyle.Overhead: return 0.55f; // from 55% of the arc above to 45% below
                case SwingStyle.Thrust: return 0.3f;    // as soon as a thrust can hit
                default: return 0.5f;                   // slashes (and a spin's opening slash) sweep evenly across
            }
        }

        /// <summary>Can the swing hit anything at progress <paramref name="s"/>? (Not while still wound back.)</summary>
        public static bool CanHit(SwingStyle style, float s) => style == SwingStyle.Thrust ? s >= 0.3f && s <= 1f : s >= 0f && s <= 1f;

        /// <summary>Where the weapon floats while held still.</summary>
        public static WeaponPose Idle(MeleeWeapon weapon) => new WeaponPose(weapon.HoldOffset, weapon.HoldRotation);

        /// <summary>Where the weapon is at progress <paramref name="s"/> of a swing (also below 0, wound back).</summary>
        public static WeaponPose Swing(SwingStyle style, float s, float arc, bool mirrored)
        {
            // A spin first slashes in to the middle of the view like any slash, with the player standing still, so it
            // lands on what is aimed at. Only then does the player turn (SpinTurn), the blade held out in the middle.
            if (style == SwingStyle.Spin) return Swing(SwingStyle.Slash, Mathf.Min(s, SpinHold), 110f, mirrored);
            if (style == SwingStyle.Thrust)
            {
                float z = Mathf.LerpUnclamped(0.4f, 0.95f, ThrustExtension(s));
                return new WeaponPose(new Vector3(0.14f, -0.17f, z), Quaternion.Euler(88f, 0f, 0f));
            }

            Quaternion sweep = Sweep(style, s, arc, mirrored);
            // Out in front along the sweep, blade (the prefab's +Y) pointing the way the swing points...
            Vector3 position = sweep * new Vector3(0f, -0.12f, 0.6f);
            Vector3 blade = sweep * Quaternion.Euler(80f, 0f, 0f) * Vector3.up;
            // ...with its edge (the prefab's +X) leading the way it moves.
            return new WeaponPose(position, EdgeLeading(blade, sweep * Motion(style, mirrored)));
        }

        /// <summary>Which way (before the sweep's turn) a swing moves: right to left, left to right, or down.</summary>
        static Vector3 Motion(SwingStyle style, bool mirrored) =>
            style == SwingStyle.Overhead ? Vector3.down : mirrored ? Vector3.right : Vector3.left;

        /// <summary>A turn that points a weapon's +Y along <paramref name="blade"/> and its edge (+X) as near
        /// <paramref name="motion"/> as it can be.</summary>
        public static Quaternion EdgeLeading(Vector3 blade, Vector3 motion)
        {
            blade.Normalize();
            Vector3 edge = Vector3.ProjectOnPlane(motion, blade);
            if (edge.sqrMagnitude < 1e-8f) edge = Vector3.ProjectOnPlane(Vector3.right, blade);
            Vector3 flat = Vector3.Cross(edge.normalized, blade); // +Z, the way the flat faces
            return Quaternion.LookRotation(flat, blade);
        }

        /// <summary>
        /// How much of a swing's damage lands on something hit <paramref name="degrees"/> off the centre of the view:
        /// all of it dead centre, halving every <paramref name="halfDamageAngle"/> degrees further out. 0 = no falloff.
        /// </summary>
        public static float CentreFalloff(float degrees, float halfDamageAngle) =>
            halfDamageAngle <= 0f ? 1f : Mathf.Pow(0.5f, Mathf.Max(0f, degrees) / halfDamageAngle);

        /// <summary>Where (in slash progress) a spin holds the blade while the player turns: the middle of the view.
        /// The turn waits until the blade gets there.</summary>
        public const float SpinHold = 0.5f;

        /// <summary>
        /// How much (0..1) of its turn a spin that started at <paramref name="start"/> has made at progress
        /// <paramref name="s"/>: none until the blade reaches the middle of the view (<see cref="SpinHold"/>), then
        /// the rest of the swing's time, easing out to the power <paramref name="sharpness"/> like the swing itself.
        /// </summary>
        public static float SpinTurn(float start, float s, float sharpness)
        {
            float centre = TimeToReach(start, SpinHold, sharpness);
            float t = TimeToReach(start, s, sharpness);
            if (t <= centre) return 0f;
            if (centre >= 1f) return 1f;
            return SwingProgress(0f, (t - centre) / (1f - centre), sharpness);
        }

        /// <summary>Shortest a spin takes, as a fraction of its swing time (which is for a half turn).</summary>
        public const float MinSpinTime = 1f / 3f;

        /// <summary>Degrees a spin turns at <paramref name="charge"/>: from <paramref name="low"/> to
        /// <paramref name="high"/> exponentially, so it stays small until the charge is nearly full.</summary>
        public static float SpinArc(float low, float high, float charge)
        {
            charge = Mathf.Clamp01(charge);
            low = Mathf.Max(1f, low);
            high = Mathf.Max(low, high);
            return low * Mathf.Pow(high / low, charge);
        }

        /// <summary>Damage share for the <paramref name="index"/>th thing (0 = first) one swing hits: Hit Falloff
        /// to that power.</summary>
        public static float HitFalloff(int index, float falloff) =>
            index <= 0 ? 1f : Mathf.Pow(Mathf.Clamp01(falloff), index);

        /// <summary>
        /// Where the weapon is drawn back while winding up to <paramref name="charge"/>: cocked to the side it will
        /// swing from (raised for an overhead, pulled in for a thrust), but kept in view so the charge can be seen.
        /// The swing itself then sweeps out from its start, which can be well off screen.
        /// </summary>
        public static WeaponPose WindUp(SwingStyle style, float charge, bool mirrored)
        {
            charge = Mathf.Clamp01(charge);
            if (style == SwingStyle.Spin) style = SwingStyle.Slash;
            switch (style)
            {
                case SwingStyle.Slash:
                {
                    float side = mirrored ? -1f : 1f;
                    var position = new Vector3(side * Mathf.Lerp(0.24f, 0.3f, charge), Mathf.Lerp(-0.22f, -0.18f, charge), Mathf.Lerp(0.55f, 0.5f, charge));
                    // Blade up, leaning back and out toward the side it swings from, edge toward the slash.
                    var rotation = Quaternion.Euler(Mathf.Lerp(-15f, -30f, charge), 0f, -side * Mathf.Lerp(40f, 60f, charge));
                    Vector3 blade = rotation * Vector3.up;
                    return new WeaponPose(position, EdgeLeading(blade, new Vector3(-side, 0f, 0f)));
                }
                case SwingStyle.Overhead:
                {
                    var position = new Vector3(Mathf.Lerp(0.14f, 0.08f, charge), Mathf.Lerp(-0.24f, -0.2f, charge), Mathf.Lerp(0.55f, 0.5f, charge));
                    // Raised high, tipping back over the head, edge toward the chop (forward).
                    var rotation = Quaternion.Euler(Mathf.Lerp(-10f, -30f, charge), 0f, Mathf.Lerp(-12f, -6f, charge));
                    Vector3 blade = rotation * Vector3.up;
                    return new WeaponPose(position, EdgeLeading(blade, Vector3.forward));
                }
                default:
                    return new WeaponPose(new Vector3(0.14f, -0.19f, Mathf.Lerp(0.45f, 0.38f, charge)), Quaternion.Euler(88f, 0f, 0f));
            }
        }

        // ---- The swept blade ----

        /// <summary>
        /// How far from the eyes the tip of a blade <paramref name="bladeEnd"/> metres long (grip to tip) is when a
        /// swing points straight ahead: the reach a weapon really has when only the drawn blade hits.
        /// </summary>
        public static float DrawnReach(float bladeEnd, float arc = 90f)
        {
            WeaponPose ahead = Swing(SwingStyle.Slash, 0.5f, arc, false);
            return (ahead.Position + ahead.Rotation * Vector3.up * Mathf.Max(0f, bladeEnd)).magnitude;
        }

        /// <summary>
        /// The tip pushed on along the blade's own line until it is <paramref name="reach"/> from the eyes, so a weapon
        /// drawn small and close to the view still reaches as far as its Reach. Never shorter than the drawn blade.
        /// </summary>
        public static Vector3 StretchToReach(Vector3 eye, Vector3 hilt, Vector3 tip, float reach)
        {
            Vector3 along = tip - hilt;
            float length = along.magnitude;
            if (length < 1e-5f || reach <= 0f) return tip;
            along /= length;
            // |hilt + along d - eye| = reach, the far root.
            Vector3 m = hilt - eye;
            float b = Vector3.Dot(m, along);
            float c = m.sqrMagnitude - reach * reach;
            float disc = b * b - c;
            if (disc < 0f) return tip;
            float d = -b + Mathf.Sqrt(disc);
            return d > length ? hilt + along * d : tip;
        }

        /// <summary>
        /// The blade part way (<paramref name="t"/> 0..1) from <paramref name="from"/> to <paramref name="to"/>. Hilt and
        /// tip turn round the eyes (and stretch) rather than cutting straight across, so a sub-step of a fast swing is
        /// on the arc the blade really went round.
        /// </summary>
        public static BladeFrame Between(BladeFrame from, BladeFrame to, float t)
        {
            Vector3 eye = Vector3.Lerp(from.Eye, to.Eye, t);
            return new BladeFrame(eye,
                eye + Vector3.Slerp(from.Hilt - from.Eye, to.Hilt - to.Eye, t),
                eye + Vector3.Slerp(from.Tip - from.Eye, to.Tip - to.Eye, t));
        }

        /// <summary>
        /// How many sub-steps the blade needs between two frames so nothing slips through it: each step turns the blade
        /// no more than <paramref name="maxDegrees"/> round the eyes and moves no part of it more than one
        /// <paramref name="radius"/>. At least 1, at most <paramref name="maxSteps"/>.
        /// </summary>
        public static int SweepSteps(BladeFrame from, BladeFrame to, float radius, float maxDegrees = 4f, int maxSteps = 64)
        {
            float degrees = Mathf.Max(Vector3.Angle(from.Tip - from.Eye, to.Tip - to.Eye), Vector3.Angle(from.Hilt - from.Eye, to.Hilt - to.Eye));
            // Chord length undercounts an arc, so go by the arc.
            float tipArc = Mathf.Deg2Rad * degrees * Mathf.Max((from.Tip - from.Eye).magnitude, (to.Tip - to.Eye).magnitude);
            float travel = Mathf.Max(tipArc, Vector3.Distance(from.Tip, to.Tip), Vector3.Distance(from.Hilt, to.Hilt));
            int byAngle = maxDegrees > 0f ? Mathf.CeilToInt(degrees / maxDegrees) : 1;
            int byTravel = radius > 0f ? Mathf.CeilToInt(travel / radius) : 1;
            return Mathf.Clamp(Mathf.Max(byAngle, byTravel), 1, Mathf.Max(1, maxSteps));
        }

        /// <summary>The nearest point to <paramref name="point"/> on the segment from <paramref name="a"/> to
        /// <paramref name="b"/>.</summary>
        public static Vector3 ClosestOnSegment(Vector3 point, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float lengthSq = ab.sqrMagnitude;
            if (lengthSq < 1e-10f) return a;
            return a + ab * Mathf.Clamp01(Vector3.Dot(point - a, ab) / lengthSq);
        }

        /// <summary>Does a blade (as a capsule of <paramref name="radius"/>) swept from <paramref name="from"/> to
        /// <paramref name="to"/> in <paramref name="steps"/> sub-steps come within reach of a sphere at
        /// <paramref name="point"/>? (What the physics casts do, for tests and for checking hits on the server.)</summary>
        public static bool SweptTouches(BladeFrame from, BladeFrame to, int steps, float radius, Vector3 point, float pointRadius = 0f)
        {
            steps = Mathf.Max(1, steps);
            float reach = radius + pointRadius;
            for (int i = 0; i <= steps; i++)
            {
                BladeFrame frame = Between(from, to, (float)i / steps);
                if ((ClosestOnSegment(point, frame.Hilt, frame.Tip) - point).sqrMagnitude <= reach * reach) return true;
            }
            return false;
        }

        /// <summary>
        /// Which way a hit at <paramref name="point"/> is pushed: the way that part of the blade was moving (from
        /// <paramref name="before"/> to <paramref name="now"/>), turned a little outward from the eyes. A blade moving
        /// along its own length (a thrust) pushes along it.
        /// </summary>
        public static Vector3 BladeKnock(BladeFrame before, BladeFrame now, Vector3 point)
        {
            Vector3 alongNow = now.Tip - now.Hilt;
            float length = alongNow.magnitude;
            float s = length > 1e-5f ? Mathf.Clamp01(Vector3.Dot(point - now.Hilt, alongNow) / (length * length)) : 1f;
            Vector3 motion = Vector3.Lerp(now.Hilt, now.Tip, s) - Vector3.Lerp(before.Hilt, before.Tip, s);
            Vector3 outward = point - now.Eye;
            outward = outward.sqrMagnitude > 1e-8f ? outward.normalized : (length > 1e-5f ? alongNow / length : Vector3.forward);
            if (motion.sqrMagnitude < 1e-8f) return outward;
            return (motion.normalized + outward * 0.5f).normalized;
        }

        /// <summary>Smooth 0..1 blend.</summary>
        public static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }
    }
}
