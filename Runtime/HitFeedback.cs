using System;
using System.Collections.Generic;
using UnityEngine;

namespace Cleave
{
    /// <summary>
    /// Plays every blow on this machine (<see cref="Impacts"/>) from a Hit Feedback Profile: a sound at the contact
    /// point, a flash on what was struck, a burst of sparks, and, when this machine's own player swung, a moment of
    /// hitstop (Attacker.Freeze) and a small kick of the camera. Put one in a scene that stays loaded (or make one
    /// from code); one per machine.
    ///
    /// Hooks for the game: <see cref="PlayClip"/> plays the sounds (set it to route them through your own audio,
    /// occlusion and all), and <see cref="SparkMade"/> is raised once for each spark burst object it makes, to add
    /// your own components to it (a print style, say).
    /// </summary>
    [DefaultExecutionOrder(1000)] // after the swings, so the camera kick goes on top of the view
    [DisallowMultipleComponent]
    public class HitFeedback : MonoBehaviour
    {
        [SerializeField] HitFeedbackProfile profile;
        [Tooltip("What the camera kick turns. Empty = the main camera.")]
        [SerializeField] Transform kickTarget;

        /// <summary>Plays a sound: clip, where, volume, how far it is heard, pitch. Null = a plain 3D AudioSource.</summary>
        public static Func<AudioClip, Vector3, float, float, float, AudioSource> PlayClip { get; set; }

        /// <summary>A spark burst object was made (each is made once and used again).</summary>
        public static event Action<GameObject> SparkMade;

        /// <summary>The one on this machine (the last one enabled).</summary>
        public static HitFeedback Instance { get; private set; }

        public HitFeedbackProfile Profile
        {
            get => profile;
            set => profile = value;
        }

        readonly List<SparkBurst> bursts = new List<SparkBurst>();
        readonly List<AudioSource> voices = new List<AudioSource>();
        Material defaultSparkMaterial;

        // Camera kick: degrees still on the view (pitch, yaw), and the camera's own turn under it.
        Vector2 kick;
        Transform kicked;
        Quaternion kickRest;
        bool kicking;

        void OnEnable()
        {
            Instance = this;
            Impacts.Landed += OnImpact;
        }

        void OnDisable()
        {
            Impacts.Landed -= OnImpact;
            if (Instance == this) Instance = null;
            EndKick();
        }

        void OnDestroy()
        {
            if (defaultSparkMaterial != null) Destroy(defaultSparkMaterial);
        }

        void OnImpact(Impact impact)
        {
            if (profile == null) return;
            PlaySound(impact);
            bool clanks = impact.Clanks;
            if (profile.flash && !clanks)
                HitFlash.On(impact.Target).Flash(profile.flashColor, profile.flashStrength, profile.flashTime);
            if (profile.sparks) Sparks(impact, clanks);

            // The player who was hit (or whose guard took it) feels it.
            if (impact.OnMe)
            {
                float hurt = profile.HurtKickFor(impact);
                if (hurt > 0f) Kick(hurt, impact.Direction);
            }
            if (!impact.Mine) return;

            if (profile.hitstop && (!clanks || profile.hitstopOnWorld))
                impact.Attacker.Freeze(impact.Charged ? profile.chargedHitstopTime : profile.hitstopTime);
            if (profile.cameraKick)
                Kick(impact.Charged ? profile.chargedKickDegrees : profile.kickDegrees, impact.Direction);
        }

        // ---- Sound ----

        void PlaySound(in Impact impact)
        {
            if (!profile.sounds) return;
            AudioClip[] clips = profile.SoundsFor(impact);
            if (clips == null || clips.Length == 0) return;
            AudioClip clip = clips[UnityEngine.Random.Range(0, clips.Length)];
            if (clip == null) return;
            float volume = Mathf.Min(1f, profile.volume * (impact.Charged ? profile.chargedVolume : 1f));
            float pitch = UnityEngine.Random.Range(profile.pitch.x, profile.pitch.y);
            if (PlayClip != null) PlayClip(clip, impact.Point, volume, profile.maxDistance, pitch);
            else PlayPlain(clip, impact.Point, volume, profile.maxDistance, pitch);
        }

        AudioSource PlayPlain(AudioClip clip, Vector3 at, float volume, float maxDistance, float pitch)
        {
            AudioSource voice = null;
            foreach (AudioSource v in voices)
                if (v != null && !v.isPlaying) { voice = v; break; }
            if (voice == null)
            {
                var go = new GameObject("Hit Sound");
                go.transform.SetParent(transform, false);
                voice = go.AddComponent<AudioSource>();
                voice.playOnAwake = false;
                voice.spatialBlend = 1f;
                voice.rolloffMode = AudioRolloffMode.Logarithmic;
                voice.minDistance = 1f;
                voice.dopplerLevel = 0f;
                voices.Add(voice);
            }
            voice.transform.position = at;
            voice.clip = clip;
            voice.volume = volume;
            voice.pitch = pitch;
            voice.maxDistance = maxDistance;
            voice.Play();
            return voice;
        }

        // ---- Sparks ----

        void Sparks(in Impact impact, bool clanks)
        {
            bool hit = !clanks;
            int count = hit ? profile.hitSparkCount : profile.sparkCount;
            if (count <= 0) return;
            Vector3 normal = impact.Normal.sqrMagnitude > 1e-6f ? impact.Normal.normalized
                : impact.Direction.sqrMagnitude > 1e-6f ? -impact.Direction.normalized : Vector3.up;
            SparkBurst burst = TakeBurst(count);
            burst.Play(impact.Point, normal, hit ? profile.hitSparkColor : profile.sparkColor, count,
                profile.sparkSpeed * (hit ? 0.6f : 1f), profile.sparkLife, profile.sparkSize, profile.sparkGravity);
        }

        SparkBurst TakeBurst(int count)
        {
            foreach (SparkBurst b in bursts)
                if (b != null && !b.Playing) return b;
            var go = new GameObject("Hit Sparks");
            go.transform.SetParent(transform, false);
            var burst = go.AddComponent<SparkBurst>();
            burst.Build(Mathf.Max(count, Mathf.Max(profile.sparkCount, profile.hitSparkCount)), SparkMaterial());
            bursts.Add(burst);
            SparkMade?.Invoke(go);
            return burst;
        }

        Material SparkMaterial()
        {
            if (profile.sparkMaterial != null) return profile.sparkMaterial;
            if (defaultSparkMaterial == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
                if (shader == null) shader = Shader.Find("Unlit/Color");
                if (shader == null) shader = Shader.Find("Sprites/Default");
                defaultSparkMaterial = new Material(shader) { name = "Hit Sparks" };
            }
            return defaultSparkMaterial;
        }

        // ---- Camera kick ----

        /// <summary>Knocks the view by about <paramref name="degrees"/>: up, and a little against
        /// <paramref name="direction"/> (the blow's motion).</summary>
        public void Kick(float degrees, Vector3 direction)
        {
            Transform target = kickTarget != null ? kickTarget : Camera.main != null ? Camera.main.transform : null;
            if (target == null || degrees <= 0f) return;
            if (kicking && kicked != target) EndKick();
            if (!kicking)
            {
                kicked = target;
                kickRest = target.localRotation;
                kicking = true;
            }
            float side = direction.sqrMagnitude > 1e-6f ? Vector3.Dot(direction.normalized, target.right) : 0f;
            kick += new Vector2(degrees, -side * degrees * 0.6f);
        }

        void LateUpdate()
        {
            if (!kicking) return;
            if (kicked == null)
            {
                kicking = false;
                return;
            }
            float rate = profile != null ? profile.kickReturn : 16f;
            kick *= Mathf.Exp(-rate * Time.deltaTime);
            if (kick.sqrMagnitude < 1e-4f)
            {
                EndKick();
                return;
            }
            kicked.localRotation = kickRest * Quaternion.Euler(-kick.x, kick.y, 0f);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            PlayClip = null;
            SparkMade = null;
            Instance = null;
        }

        void EndKick()
        {
            if (kicking && kicked != null) kicked.localRotation = kickRest;
            kicking = false;
            kicked = null;
            kick = Vector2.zero;
        }
    }
}
