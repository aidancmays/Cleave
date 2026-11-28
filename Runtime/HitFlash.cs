using System;
using System.Collections.Generic;
using UnityEngine;

namespace Cleave
{
    /// <summary>A quick tint on everything an object draws (MaterialPropertyBlock, so its materials are untouched).
    /// Added by HitFeedback to whatever is struck.</summary>
    [DisallowMultipleComponent]
    public class HitFlash : MonoBehaviour
    {
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");
        readonly List<Renderer> renderers = new List<Renderer>();
        MaterialPropertyBlock block;
        Color color;
        float strength, time, left;

        public static HitFlash On(GameObject target) =>
            target.TryGetComponent(out HitFlash flash) ? flash : target.AddComponent<HitFlash>();

        public void Flash(Color color, float strength, float seconds)
        {
            this.color = color;
            this.strength = strength;
            time = Mathf.Max(0.01f, seconds);
            left = time;
            renderers.Clear();
            GetComponentsInChildren(false, renderers);
            renderers.RemoveAll(r => !(r is MeshRenderer) && !(r is SkinnedMeshRenderer));
            enabled = true;
            Apply(strength);
        }

        void Update()
        {
            if (left <= 0f)
            {
                enabled = false;
                return;
            }
            left -= Time.deltaTime;
            if (left <= 0f)
            {
                Clear();
                enabled = false;
                return;
            }
            float t = left / time;
            Apply(strength * t * t);
        }

        void Apply(float amount)
        {
            block ??= new MaterialPropertyBlock();
            foreach (Renderer r in renderers)
            {
                if (r == null) continue;
                Material[] materials = r.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    Material m = materials[i];
                    if (m == null) continue;
                    block.Clear();
                    if (m.HasProperty(BaseColor)) block.SetColor(BaseColor, Color.Lerp(m.GetColor(BaseColor), color, amount));
                    if (m.HasProperty(ColorId)) block.SetColor(ColorId, Color.Lerp(m.GetColor(ColorId), color, amount));
                    r.SetPropertyBlock(block, i);
                }
            }
        }

        void Clear()
        {
            foreach (Renderer r in renderers)
                if (r != null)
                    for (int i = 0; i < r.sharedMaterials.Length; i++) r.SetPropertyBlock(null, i);
            renderers.Clear();
        }

        void OnDisable()
        {
            if (left > 0f) Clear();
            left = 0f;
        }
    }
}
