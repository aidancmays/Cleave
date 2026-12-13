using UnityEngine;

namespace Cleave
{
    /// <summary>
    /// The root of a bow's floating prefab: what is drawn in front of the player while they hold it, and which
    /// RangedWeapon it shoots as. Model it standing along +Y with the grip at the origin, shooting along +Z. The Archer
    /// moves it between its hold and drawn poses; colliders and rigidbodies on it are removed when it is put in view.
    /// </summary>
    [DisallowMultipleComponent]
    public class BowView : MonoBehaviour
    {
        [SerializeField] RangedWeapon weapon;
        [Tooltip("Optional. The middle of the string: pulled back along -Z by Pull as the bow is drawn. Put the nocked arrow under it.")]
        [SerializeField] Transform nock;
        [Tooltip("Metres the string comes back at full draw.")]
        [Min(0f)] [SerializeField] float pull = 0.35f;
        [Tooltip("Optional. The arrow on the string, shown only while drawing.")]
        [SerializeField] GameObject nockedArrow;
        [Tooltip("What flies when it shoots (a model pointing along +Z, no colliders needed). A Projectile is added to each copy.")]
        [SerializeField] GameObject projectile;
        [Tooltip("Optional. Line renderers drawn from each limb tip to the nock (the string).")]
        [SerializeField] LineRenderer[] strings = new LineRenderer[0];
        [Tooltip("Optional. The limb tips the string runs to, matching Strings.")]
        [SerializeField] Transform[] limbTips = new Transform[0];

        Vector3 nockRest;
        bool hasRest;

        public RangedWeapon Weapon
        {
            get => weapon;
            set => weapon = value;
        }

        public GameObject Projectile
        {
            get => projectile;
            set => projectile = value;
        }

        public Transform Nock => nock;

        /// <summary>Sets how far the string is pulled back (0..1) and whether an arrow is on it.</summary>
        public void Pose(float draw, bool arrowShown)
        {
            if (nock != null)
            {
                if (!hasRest)
                {
                    nockRest = nock.localPosition;
                    hasRest = true;
                }
                nock.localPosition = nockRest + Vector3.back * (pull * Mathf.Clamp01(draw));
            }
            if (nockedArrow != null && nockedArrow.activeSelf != arrowShown) nockedArrow.SetActive(arrowShown);
            if (nock == null) return;
            for (int i = 0; i < strings.Length && i < limbTips.Length; i++)
            {
                if (strings[i] == null || limbTips[i] == null) continue;
                strings[i].useWorldSpace = true;
                strings[i].positionCount = 2;
                strings[i].SetPosition(0, limbTips[i].position);
                strings[i].SetPosition(1, nock.position);
            }
        }
    }
}
