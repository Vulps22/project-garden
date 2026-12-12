using System.Collections;
using UnityEngine;

namespace Vulps22.Test.GrowAGarden.Crops
{
    /// <summary>
    /// A lightning strike, local on every client: a jagged bolt from the cloud to the ground, a white flash, a thunder
    /// crack, and a scorch with a puff of smoke that fade where it hit. Lives on its own object, so the cloud that
    /// threw it can be gone before it ends.
    /// </summary>
    public class Storm : MonoBehaviour
    {
        private const float BoltSeconds = 0.3f;
        private const float ScorchSeconds = 8f;

        public static void Strike(Vector3 from, Vector3 to, Material bolt, Material smoke, Material scorch, AudioClip thunder)
        {
            var go = new GameObject("Storm");
            go.transform.position = to;
            go.AddComponent<Storm>().StartCoroutine(go.GetComponent<Storm>().Run(from, to, bolt, smoke, scorch, thunder));
        }

        private IEnumerator Run(Vector3 from, Vector3 to, Material boltMaterial, Material smokeMaterial, Material scorchMaterial, AudioClip thunder)
        {
            LineRenderer bolt = Bolt(from, to, boltMaterial);
            Light flash = Flash(to);
            if (thunder != null) AudioSource.PlayClipAtPoint(thunder, to, 1f);
            ParticleSystem smoke = Smoke(to, smokeMaterial);
            (Renderer scorch, Material ownScorch) = Scorch(to, scorchMaterial);

            for (float t = 0f; t < BoltSeconds; t += Time.deltaTime)
            {
                float k = 1f - t / BoltSeconds;
                bolt.enabled = Random.value < 0.8f;
                flash.intensity = 12f * k * k;
                yield return null;
            }
            Destroy(bolt.gameObject);
            Destroy(flash.gameObject);

            Color start = ownScorch != null && ownScorch.HasProperty("_BaseColor") ? ownScorch.GetColor("_BaseColor") : Color.black;
            for (float t = 0f; t < ScorchSeconds; t += Time.deltaTime)
            {
                if (ownScorch != null) ownScorch.SetColor("_BaseColor", new Color(start.r, start.g, start.b, start.a * (1f - t / ScorchSeconds)));
                yield return null;
            }
            if (ownScorch != null) Destroy(ownScorch);
            if (scorch != null) Destroy(scorch.gameObject);
            while (smoke != null && smoke.IsAlive()) yield return null;
            Destroy(gameObject);
        }

        private LineRenderer Bolt(Vector3 from, Vector3 to, Material material)
        {
            var go = new GameObject("Bolt");
            go.transform.SetParent(transform, false);
            LineRenderer line = go.AddComponent<LineRenderer>();
            const int points = 14;
            line.positionCount = points;
            float jitter = Vector3.Distance(from, to) * 0.06f;
            for (int i = 0; i < points; i++)
            {
                float k = i / (points - 1f);
                Vector3 p = Vector3.Lerp(from, to, k);
                if (i > 0 && i < points - 1) p += new Vector3(Random.Range(-jitter, jitter), 0f, Random.Range(-jitter, jitter));
                line.SetPosition(i, p);
            }
            line.widthCurve = new AnimationCurve(new Keyframe(0f, 0.12f), new Keyframe(1f, 0.04f));
            line.sharedMaterial = material;
            line.startColor = line.endColor = new Color(0.85f, 0.9f, 1f, 1f);
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return line;
        }

        private Light Flash(Vector3 at)
        {
            var go = new GameObject("Flash");
            go.transform.SetParent(transform, false);
            go.transform.position = at + Vector3.up * 1.5f;
            Light light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.range = 18f;
            light.color = new Color(0.85f, 0.9f, 1f);
            light.intensity = 12f;
            light.shadows = LightShadows.None;
            return light;
        }

        private ParticleSystem Smoke(Vector3 at, Material material)
        {
            var go = new GameObject("Smoke");
            go.transform.SetParent(transform, false);
            go.transform.SetPositionAndRotation(at, Quaternion.Euler(-90f, 0f, 0f));
            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ParticleSystem.MainModule main = ps.main;
            main.duration = 1.5f;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(2f, 3.5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.3f, 0.7f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.25f, 0.5f);
            main.startColor = new Color(0.35f, 0.33f, 0.3f, 0.7f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            ParticleSystem.EmissionModule emission = ps.emission;
            emission.rateOverTime = 14f;
            ParticleSystem.ShapeModule shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 15f;
            shape.radius = 0.15f;
            ParticleSystem.SizeOverLifetimeModule size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(1f, 2.2f)));
            ParticleSystem.ColorOverLifetimeModule colour = ps.colorOverLifetime;
            colour.enabled = true;
            var fade = new Gradient();
            fade.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                         new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            colour.color = fade;
            go.GetComponent<ParticleSystemRenderer>().sharedMaterial = material;
            ps.Play();
            return ps;
        }

        private (Renderer, Material) Scorch(Vector3 at, Material material)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(go.GetComponent<Collider>());
            go.name = "Scorch";
            go.transform.SetParent(transform, false);
            go.transform.SetPositionAndRotation(at + Vector3.up * 0.02f, Quaternion.Euler(90f, Random.Range(0f, 360f), 0f));
            go.transform.localScale = Vector3.one * 0.7f;
            Renderer renderer = go.GetComponent<Renderer>();
            Material own = material != null ? new Material(material) : null;
            renderer.sharedMaterial = own;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return (renderer, own);
        }
    }
}
