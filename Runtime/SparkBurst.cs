using System;
using System.Collections.Generic;
using UnityEngine;

namespace Cleave
{
    /// <summary>A few small pieces thrown out from a point, falling and shrinking away (HitFeedback's sparks). Made of
    /// plain mesh renderers so print styles that follow moving meshes carry onto them.</summary>
    public class SparkBurst : MonoBehaviour
    {
        Transform[] pieces = Array.Empty<Transform>();
        Renderer[] renderers = Array.Empty<Renderer>();
        Vector3[] velocities = Array.Empty<Vector3>();
        int live;
        float age, life, size, gravity;
        MaterialPropertyBlock block;
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId = Shader.PropertyToID("_Color");

        public bool Playing => live > 0 && age < life;

        public void Build(int count, Material material)
        {
            pieces = new Transform[count];
            renderers = new Renderer[count];
            velocities = new Vector3[count];
            Mesh cube = CubeMesh();
            for (int i = 0; i < count; i++)
            {
                var go = new GameObject("Spark");
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = cube;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = material;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                pieces[i] = go.transform;
                renderers[i] = r;
                go.SetActive(false);
            }
        }

        public void Play(Vector3 at, Vector3 normal, Color color, int count, float speed, float life, float size, float gravity)
        {
            transform.position = at;
            live = Mathf.Min(count, pieces.Length);
            age = 0f;
            this.life = life;
            this.size = size;
            this.gravity = gravity;
            block ??= new MaterialPropertyBlock();
            block.SetColor(BaseColor, color);
            block.SetColor(ColorId, color);
            for (int i = 0; i < pieces.Length; i++)
            {
                bool on = i < live;
                pieces[i].gameObject.SetActive(on);
                if (!on) continue;
                // Out over the surface's side, in a wide cone.
                Vector3 spread = (normal + UnityEngine.Random.insideUnitSphere * 0.9f).normalized;
                if (Vector3.Dot(spread, normal) < 0f) spread = Vector3.Reflect(spread, normal);
                velocities[i] = spread * speed * UnityEngine.Random.Range(0.5f, 1.2f);
                pieces[i].localPosition = Vector3.zero;
                pieces[i].localRotation = UnityEngine.Random.rotation;
                pieces[i].localScale = Vector3.one * size;
                renderers[i].SetPropertyBlock(block);
            }
            enabled = true;
        }

        void Update()
        {
            if (live <= 0) return;
            float dt = Time.deltaTime;
            age += dt;
            if (age >= life)
            {
                for (int i = 0; i < live; i++) pieces[i].gameObject.SetActive(false);
                live = 0;
                return;
            }
            float scale = size * (1f - age / life);
            for (int i = 0; i < live; i++)
            {
                velocities[i] += Vector3.down * gravity * dt;
                Vector3 v = velocities[i];
                pieces[i].localPosition += v * dt;
                // Stretched along the way it flies, like a streak.
                if (v.sqrMagnitude > 1e-4f) pieces[i].localRotation = Quaternion.LookRotation(v);
                pieces[i].localScale = new Vector3(scale, scale, scale * 3f);
            }
        }

        static Mesh cubeMesh;

        static Mesh CubeMesh()
        {
            if (cubeMesh != null) return cubeMesh;
            var temp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cubeMesh = temp.GetComponent<MeshFilter>().sharedMesh;
            Destroy(temp);
            return cubeMesh;
        }
    }
}
