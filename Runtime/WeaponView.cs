using UnityEngine;

namespace Cleave
{
    /// <summary>
    /// The root of a weapon's floating prefab: what is drawn in front of the player while they hold it, and which
    /// MeleeWeapon it swings as. Model it pointing along +Y with the grip at the origin; the Attacker moves it about.
    /// Colliders and rigidbodies on it are removed when it is put in view (Attacker.Hold), so it never bumps into
    /// the player or blocks its own swings.
    /// </summary>
    [DisallowMultipleComponent]
    public class WeaponView : MonoBehaviour
    {
        [SerializeField] MeleeWeapon weapon;
        [Tooltip("Where the cutting part starts, in metres up +Y from the grip. Below 0 = a quarter of the way up the model.")]
        [SerializeField] float bladeStart = -1f;
        [Tooltip("Where the tip is, in metres up +Y from the grip. 0 = the top of the model.")]
        [Min(0f)] [SerializeField] float bladeEnd = 0f;

        float measuredTop = -1f;

        public MeleeWeapon Weapon
        {
            get => weapon;
            set => weapon = value;
        }

        /// <summary>The blade along the view's +Y, in its own space: where the cutting part starts and the tip.</summary>
        public void BladeSpan(out float start, out float end)
        {
            float top = bladeEnd > 0f ? bladeEnd : Top();
            end = Mathf.Max(0.05f, top);
            start = bladeStart >= 0f ? Mathf.Min(bladeStart, end) : end * 0.25f;
        }

        /// <summary>How far from the eyes its tip is when swung straight ahead (SwingMath.DrawnReach): the reach its
        /// Melee Weapon should have when only the drawn blade hits.</summary>
        public float DrawnReach()
        {
            BladeSpan(out _, out float end);
            return SwingMath.DrawnReach(end * transform.lossyScale.y, weapon != null ? weapon.Arc : 90f);
        }

        /// <summary>The blade in world space, hilt to tip, as it is drawn now.</summary>
        public void Blade(out Vector3 hilt, out Vector3 tip)
        {
            BladeSpan(out float start, out float end);
            Transform t = transform;
            Vector3 up = t.up * t.lossyScale.y;
            hilt = t.position + up * start;
            tip = t.position + up * end;
        }

        // How far up +Y the model goes (its renderers' meshes, in this object's space), measured once.
        float Top()
        {
            if (measuredTop >= 0f) return measuredTop;
            float top = 0f;
            Matrix4x4 toLocal = transform.worldToLocalMatrix;
            foreach (MeshFilter filter in GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                Bounds b = filter.sharedMesh.bounds;
                Matrix4x4 m = toLocal * filter.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    top = Mathf.Max(top, m.MultiplyPoint3x4(corner).y);
                }
            }
            measuredTop = top > 0f ? top : 0.8f;
            return measuredTop;
        }
    }
}
