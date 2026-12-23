using System.Collections;
using System.Collections.Generic;
using System.Text;
using Roomfire.CameraRig;
using Roomfire.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace Roomfire.Effects
{
    /// <summary>
    /// Draws one of each kind of thing that may appear during play, without any size, while nothing happens yet
    /// (DECISIONS 165). A phone's graphics driver puts together what a kind needs (its shader, how it blends, how its
    /// mesh is laid out) when it is drawn for the first time, and the picture stands still meanwhile. Without this
    /// that was the first shot, the first hit and the first drone after every installation.
    /// </summary>
    public sealed class Rehearsal : MonoBehaviour
    {
        private const float Ahead = 0.5f;
        private static readonly int[] States =
        {
            Shader.PropertyToID("_SrcBlend"), Shader.PropertyToID("_DstBlend"), Shader.PropertyToID("_ZWrite"), Shader.PropertyToID("_Cull"),
        };

        private readonly HashSet<string> _done = new HashSet<string>();
        private readonly StringBuilder _key = new StringBuilder(256);
        private readonly List<Material> _materials = new List<Material>(4);

        /// <summary>How long each round took and its longest picture, for the telemetry's export.</summary>
        public static string Report { get; private set; } = "";
        public bool Running { get; private set; }
        /// <summary>How many kinds were shown so far.</summary>
        public int Kinds => _done.Count;

        /// <summary>One new kind a frame. What was shown before is left out, so it may be asked for again and again.</summary>
        public void Run(ArRig rig)
        {
            if (Running || rig == null) return;
            Running = true;
            StartCoroutine(Play(rig));
        }

        private void OnDisable() => Running = false;

        private IEnumerator Play(ArRig rig)
        {
            int before = _done.Count;
            float began = Time.realtimeSinceStartup, longest = 0f;
            var all = FindObjectsByType<Renderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            System.Array.Sort(all, (a, b) => Turn(a).CompareTo(Turn(b)));
            foreach (var r in all)
            {
                if (r == null) continue; // gone since
                var camera = r.gameObject.layer == Layers.ViewModel ? rig.ViewModelCamera : rig.WorldCamera;
                if ((camera.cullingMask & (1 << r.gameObject.layer)) == 0) continue; // never drawn
                Mesh mesh = null;
                if (r is ParticleSystemRenderer)
                {
                    if (!r.gameObject.activeInHierarchy || !_done.Add("particles " + r.name)) continue;
                    var spot = rig.WorldCamera.transform;
                    var p = new ParticleSystem.EmitParams
                    {
                        position = spot.position + spot.forward * Ahead, velocity = Vector3.zero,
                        startSize = 1e-5f, startColor = new Color32(0, 0, 0, 0), startLifetime = 1f,
                    };
                    r.GetComponent<ParticleSystem>().Emit(p, 1);
                    yield return null;
                    longest = Mathf.Max(longest, Time.unscaledDeltaTime);
                    continue;
                }
                if (r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var filter)) mesh = filter.sharedMesh;
                if (mesh == null && !(r is LineRenderer)) continue; // the hands are drawn from the first frame on

                r.GetSharedMaterials(_materials);
                foreach (var material in _materials.ToArray())
                {
                    if (material == null || !_done.Add(Kind(material, mesh))) continue;
                    var stand = StandIn(r, material, mesh, camera.transform, out var made);
                    yield return null;
                    longest = Mathf.Max(longest, Time.unscaledDeltaTime);
                    Destroy(stand);
                    if (made != null) Destroy(made);
                }
            }
            Running = false;
            if (_done.Count == before) yield break;
            string line = (_done.Count - before) + " kinds in " + PerfTelemetry.F(Time.realtimeSinceStartup - began, "0.0") + " s, longest picture " +
                          PerfTelemetry.F(longest * 1000f, "0") + " ms";
            Report += (Report.Length > 0 ? "; " : "") + line;
            Debug.Log("[ROOMFIRE] Rehearsed " + line);
        }

        /// <summary>The weapon's effects, sparks and tracers come first: they may be needed within a second.</summary>
        private static int Turn(Renderer r) => r.gameObject.layer == Layers.ViewModel ? 0 : r is MeshRenderer ? 2 : 1;

        /// <summary>What the driver tells apart: the shader and its switches, how it is drawn, how the mesh is laid out.</summary>
        private string Kind(Material material, Mesh mesh)
        {
            _key.Length = 0;
            _key.Append(material.shader.name);
            foreach (string keyword in material.shaderKeywords) _key.Append(' ').Append(keyword);
            foreach (int state in States) _key.Append(' ').Append(material.HasProperty(state) ? material.GetFloat(state) : -1f);
            if (mesh == null) _key.Append(" line");
            else
                foreach (var a in mesh.GetVertexAttributes())
                    _key.Append(' ').Append((int)a.attribute).Append(':').Append((int)a.format).Append(':').Append(a.dimension).Append(':').Append(a.stream);
            return _key.ToString();
        }

        private static GameObject StandIn(Renderer like, Material material, Mesh mesh, Transform camera, out Mesh made)
        {
            made = null;
            var go = new GameObject("Rehearsal") { layer = like.gameObject.layer };
            go.transform.SetParent(camera, false);
            go.transform.localPosition = new Vector3(0f, 0f, Ahead);
            Renderer r;
            if (mesh == null)
            {
                var line = go.AddComponent<LineRenderer>();
                line.useWorldSpace = false;
                line.positionCount = 2;
                line.SetPosition(1, new Vector3(1e-5f, 0f, 0f));
                line.widthMultiplier = 1e-5f;
                r = line;
            }
            else
            {
                go.AddComponent<MeshFilter>().sharedMesh = made = Dot(mesh);
                r = go.AddComponent<MeshRenderer>();
            }
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = like.receiveShadows;
            r.lightProbeUsage = like.lightProbeUsage;
            r.reflectionProbeUsage = like.reflectionProbeUsage;
            return go;
        }

        /// <summary>One triangle whose corners all lie in one place, laid out in memory as <paramref name="like"/> is.</summary>
        private static Mesh Dot(Mesh like)
        {
            var dot = new Mesh { name = "Rehearsal" };
            dot.SetVertexBufferParams(3, like.GetVertexAttributes());
            for (int s = 0; s < dot.vertexBufferCount; s++)
            {
                int bytes = 3 * dot.GetVertexBufferStride(s);
                if (bytes > 0) dot.SetVertexBufferData(new byte[bytes], 0, 0, bytes, s, MeshUpdateFlags.DontRecalculateBounds);
            }
            dot.SetIndexBufferParams(3, IndexFormat.UInt16);
            dot.SetIndexBufferData(new ushort[] { 0, 1, 2 }, 0, 0, 3);
            dot.SetSubMesh(0, new SubMeshDescriptor(0, 3), MeshUpdateFlags.DontRecalculateBounds);
            dot.bounds = new Bounds(Vector3.zero, Vector3.one * 0.01f);
            return dot;
        }
    }
}
