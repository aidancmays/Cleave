using UnityEngine;

namespace Cleave
{
    /// <summary>
    /// The sums for things thrown or shot through the air under gravity (arrows, bolts, thrown knives): where they are
    /// after a time, how far they carry, how close their path passes a point (for checking a reported hit), and the
    /// wander of a shaky aim. No drag: the path is a parabola, so every machine works out the same one from the same
    /// start.
    /// </summary>
    public static class Ballistics
    {
        /// <summary>Where it is <paramref name="time"/> seconds after leaving <paramref name="origin"/>.</summary>
        public static Vector3 PositionAt(Vector3 origin, Vector3 velocity, Vector3 gravity, float time) =>
            origin + velocity * time + 0.5f * time * time * gravity;

        /// <summary>How fast and which way it is going <paramref name="time"/> seconds after leaving.</summary>
        public static Vector3 VelocityAt(Vector3 velocity, Vector3 gravity, float time) => velocity + gravity * time;

        /// <summary>
        /// Moves a shot on by <paramref name="dt"/> along its exact path (not a straight line), so how it is stepped
        /// doesn't change where it goes.
        /// </summary>
        public static void Step(ref Vector3 position, ref Vector3 velocity, Vector3 gravity, float dt)
        {
            position = PositionAt(position, velocity, gravity, dt);
            velocity = VelocityAt(velocity, gravity, dt);
        }

        /// <summary>
        /// How far (horizontally) a shot at <paramref name="speed"/> m/s and <paramref name="elevation"/> degrees above
        /// level carries before it falls back to the height it left from. <paramref name="gravity"/> is the size of
        /// gravity (positive). Infinite with no gravity.
        /// </summary>
        public static float FlatRange(float speed, float elevation, float gravity)
        {
            if (gravity <= 0f) return float.PositiveInfinity;
            return speed * speed * Mathf.Sin(2f * elevation * Mathf.Deg2Rad) / gravity;
        }

        /// <summary>How high above its start a shot climbs (gravity positive).</summary>
        public static float Apex(float speed, float elevation, float gravity)
        {
            if (gravity <= 0f) return elevation > 0f ? float.PositiveInfinity : 0f;
            float up = speed * Mathf.Sin(elevation * Mathf.Deg2Rad);
            return up > 0f ? up * up / (2f * gravity) : 0f;
        }

        /// <summary>
        /// How much a shot has dropped below the straight line it was aimed along once it has gone
        /// <paramref name="distance"/> metres (horizontally, for a level shot): the hold-over an archer allows for.
        /// </summary>
        public static float DropAt(float distance, float speed, float gravity)
        {
            if (speed <= 0f) return float.PositiveInfinity;
            float t = distance / speed;
            return 0.5f * gravity * t * t;
        }

        /// <summary>
        /// The closest the path comes to <paramref name="point"/> within <paramref name="maxTime"/> seconds, sampled in
        /// <paramref name="steps"/> straight pieces (each piece checked exactly). <paramref name="time"/> is when.
        /// </summary>
        public static float DistanceToPath(Vector3 origin, Vector3 velocity, Vector3 gravity, Vector3 point, float maxTime, out float time, int steps = 64)
        {
            steps = Mathf.Max(1, steps);
            maxTime = Mathf.Max(0f, maxTime);
            float best = float.PositiveInfinity;
            time = 0f;
            Vector3 a = origin;
            for (int i = 1; i <= steps; i++)
            {
                float t1 = maxTime * i / steps;
                Vector3 b = PositionAt(origin, velocity, gravity, t1);
                Vector3 ab = b - a;
                float lengthSq = ab.sqrMagnitude;
                float along = lengthSq > 1e-10f ? Mathf.Clamp01(Vector3.Dot(point - a, ab) / lengthSq) : 0f;
                float d = Vector3.Distance(a + ab * along, point);
                if (d < best)
                {
                    best = d;
                    time = maxTime * (i - 1 + along) / steps;
                }
                a = b;
            }
            return best;
        }

        /// <summary>
        /// A wandering aim: degrees (x: up/down, y: left/right) a shaky hold is off at <paramref name="time"/>, at most
        /// <paramref name="maxDegrees"/> times <paramref name="amount"/> (0..1) either way. Smooth over time, the same on
        /// every machine for the same seed.
        /// </summary>
        public static Vector2 Sway(float time, float amount, float maxDegrees, float rate, int seed)
        {
            if (amount <= 0f || maxDegrees <= 0f) return Vector2.zero;
            float s = (seed % 1000) * 0.6180339f;
            float t = time * Mathf.Max(0f, rate);
            float x = Mathf.PerlinNoise(t, 3.7f + s) * 2f - 1f;
            float y = Mathf.PerlinNoise(11.3f + s, t) * 2f - 1f;
            return new Vector2(Mathf.Clamp(x, -1f, 1f), Mathf.Clamp(y, -1f, 1f)) * (maxDegrees * Mathf.Clamp01(amount));
        }

        /// <summary><paramref name="forward"/> turned by a sway (degrees: x pitches up, y yaws right) about its own axes.</summary>
        public static Vector3 Swayed(Vector3 forward, Vector3 up, Vector2 sway)
        {
            if (forward.sqrMagnitude < 1e-8f) return forward;
            Quaternion look = Quaternion.LookRotation(forward, up.sqrMagnitude > 1e-8f ? up : Vector3.up);
            return (look * Quaternion.Euler(-sway.x, sway.y, 0f)) * Vector3.forward * forward.magnitude;
        }
    }
}
