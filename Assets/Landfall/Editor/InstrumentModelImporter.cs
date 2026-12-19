using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Landfall.Play;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Landfall.Editor
{
    /// <summary>
    /// Import rules for instrument models: every <c>.fbx</c> under <c>Assets/Landfall/Art/Instruments/</c> (written by the
    /// Blender scripts in tools/art through lf_common.export()).
    /// <list type="bullet">
    /// <item>Each FBX material slot maps to the shared material asset of the same name
    /// (<see cref="InstrumentMaterials"/>); no material is embedded or generated. A slot with any other name fails the
    /// import with an error.</item>
    /// <item>Blender metres are Unity metres (file scale), the prefab root is identity and children keep their local
    /// transforms (see <see cref="VerifyAxisTest"/>).</item>
    /// <item>Vertex colours are kept (red = baked AO); meshes without them get white (un-occluded).</item>
    /// <item>No animation, rig, constraints, cameras, lights, visibility or blend shapes; no colliders; mesh
    /// read/write off; normals imported from the file; no tangents (the shader needs none).</item>
    /// </list>
    /// </summary>
    public sealed class InstrumentModelImporter : AssetPostprocessor
    {
        public const string ModelFolder = "Assets/Landfall/Art/Instruments/";
        public const string AxisTestPath = ModelFolder + "Resources/Instruments/Models/AxisTest.fbx";

        // Bump to reimport every instrument model after a rule change.
        public override uint GetVersion() => 2;

        static bool Applies(string path) =>
            path.StartsWith(ModelFolder, StringComparison.Ordinal) && path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase);

        static string MaterialPath(string name) => $"{ProjectSetup.InstrumentMaterialFolder}/{name}.mat";

        void OnPreprocessModel()
        {
            if (!Applies(assetPath)) return;
            var mi = (ModelImporter)assetImporter;
            mi.globalScale = 1f;
            mi.useFileScale = true;
            mi.bakeAxisConversion = false;
            mi.importAnimation = false;
            mi.animationType = ModelImporterAnimationType.None;
            mi.importConstraints = false;
            mi.importCameras = false;
            mi.importLights = false;
            mi.importVisibility = false;
            mi.importBlendShapes = false;
            mi.isReadable = false;
            mi.addCollider = false;
            mi.meshCompression = ModelImporterMeshCompression.Off;
            mi.importNormals = ModelImporterNormals.Import;
            mi.importTangents = ModelImporterTangents.None;
            mi.preserveHierarchy = true;
            mi.sortHierarchyByName = false;
            mi.weldVertices = true;
            mi.generateSecondaryUV = false;
            mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            mi.materialLocation = ModelImporterMaterialLocation.InPrefab;
            foreach (var name in InstrumentMaterials.Names)
            {
                var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath(name));
                if (material == null)
                {
                    context.LogImportError($"InstrumentModelImporter: shared material {MaterialPath(name)} is missing; run Landfall.Editor.ProjectSetup.Apply, then reimport {assetPath}.");
                    continue;
                }
                mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), name), material);
            }
        }

        void OnPostprocessModel(GameObject root)
        {
            if (!Applies(assetPath)) return;
            foreach (Transform child in root.transform) FixFrames(child);
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var m in r.sharedMaterials)
                {
                    bool shared = m != null && InstrumentMaterials.IsKnown(m.name) && AssetDatabase.GetAssetPath(m) == MaterialPath(m.name);
                    if (!shared)
                        context.LogImportError($"InstrumentModelImporter: {assetPath}: object '{r.name}' uses material slot '{(m != null ? m.name : "<none>")}', " +
                                               $"which is not a shared instrument material. Use one of: {string.Join(", ", InstrumentMaterials.Names)}.");
                }
            }
            foreach (var f in root.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = f.sharedMesh;
                if (mesh == null || mesh.colors32.Length == mesh.vertexCount) continue;
                var white = new Color32[mesh.vertexCount];
                for (int i = 0; i < white.Length; i++) white[i] = new Color32(255, 255, 255, 255);
                mesh.colors32 = white;
            }
            foreach (var c in root.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            foreach (var a in root.GetComponentsInChildren<Animator>(true)) Object.DestroyImmediate(a);
        }

        // Blender's FBX export (axis -Z forward, Y up, no space-transform baking; lf_common.export) places every node
        // and vertex correctly but leaves each node's local frame in Blender's Z-up convention: Unity frame times
        // -90 degrees about X. Turn every node below the asset root by +90 degrees about its local X, counter-rotate
        // its mesh, and put its children back where they were, so pivots' local axes are the Unity-frame axes.
        // (bake_space_transform=True instead misplaces children of rotated pivots by centimetres.)
        static readonly Quaternion s_FrameFix = Quaternion.AngleAxis(90f, Vector3.right);

        static void FixFrames(Transform t)
        {
            var children = new List<Transform>();
            foreach (Transform c in t) children.Add(c);
            var saved = children.Select(c => (c.position, c.rotation)).ToList();
            t.rotation = t.rotation * s_FrameFix;
            var filter = t.GetComponent<MeshFilter>();
            var mesh = filter != null ? filter.sharedMesh : null;
            if (mesh != null)
            {
                var inv = Quaternion.Inverse(s_FrameFix);
                var v = mesh.vertices;
                var n = mesh.normals;
                for (int i = 0; i < v.Length; i++) v[i] = inv * v[i];
                for (int i = 0; i < n.Length; i++) n[i] = inv * n[i];
                mesh.vertices = v;
                if (n.Length == v.Length) mesh.normals = n;
                mesh.RecalculateBounds();
            }
            for (int i = 0; i < children.Count; i++) children[i].SetPositionAndRotation(saved[i].position, saved[i].rotation);
            foreach (var c in children) FixFrames(c);
        }

        // ------------------------------------------------------------------ axis self-test

        /// <summary>
        /// Checks the art pipeline's axis convention on tools/art/_selftest.py's AxisTest.fbx: prefab root identity, the
        /// PlusX/PlusY/PlusZ/Base boxes centred where lf_common.U() put them, the Pivot empty in place, children
        /// un-rotated and un-scaled, slots mapped to the shared materials, vertex colours present.
        /// -executeMethod Landfall.Editor.InstrumentModelImporter.VerifyAxisTest (exit code 1 on failure).
        /// </summary>
        public static void VerifyAxisTest()
        {
            AssetDatabase.ImportAsset(AxisTestPath, ImportAssetOptions.ForceUpdate);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AxisTestPath);
            if (prefab == null) throw new InvalidOperationException(AxisTestPath + " not found; run tools/art/_selftest.py in Blender first.");
            var log = new StringBuilder();
            bool ok = true;
            void Check(bool pass, string what)
            {
                log.AppendLine($"  {(pass ? "ok  " : "FAIL")} {what}");
                ok &= pass;
            }
            const float tol = 1e-4f;
            var root = prefab.transform;
            Check(root.localPosition.sqrMagnitude < tol * tol && Quaternion.Angle(root.localRotation, Quaternion.identity) < 0.01f
                  && (root.localScale - Vector3.one).sqrMagnitude < tol * tol,
                $"root '{root.name}' identity: pos {F(root.localPosition)} rot {F(root.localRotation.eulerAngles)} scale {F(root.localScale)}");

            var boxes = new Dictionary<string, (Vector3 centre, Vector3 size, string material)>
            {
                { "Base", (new Vector3(0f, 0.01f, 0f), new Vector3(0.3f, 0.02f, 0.3f), InstrumentMaterials.Wood) },
                { "PlusX", (new Vector3(0.1f, 0.04f, 0f), new Vector3(0.1f, 0.04f, 0.02f), InstrumentMaterials.Brass) },
                { "PlusY", (new Vector3(0f, 0.10f, 0f), new Vector3(0.02f, 0.16f, 0.02f), InstrumentMaterials.Enamel) },
                { "PlusZ", (new Vector3(0f, 0.04f, 0.12f), new Vector3(0.02f, 0.04f, 0.06f), InstrumentMaterials.Paint) },
            };
            foreach (var kv in boxes)
            {
                var t = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(c => c.name == kv.Key);
                if (t == null) { Check(false, $"{kv.Key} exists"); continue; }
                var mesh = t.GetComponent<MeshFilter>()?.sharedMesh;
                var toRoot = root.worldToLocalMatrix * t.localToWorldMatrix;
                var centre = mesh != null ? toRoot.MultiplyPoint3x4(mesh.bounds.center) : t.position;
                var size = mesh != null ? Abs(toRoot.MultiplyVector(mesh.bounds.size)) : Vector3.zero;
                Check((centre - kv.Value.centre).magnitude < 5e-4f, $"{kv.Key} centre {F(centre)} expected {F(kv.Value.centre)}");
                Check((size - kv.Value.size).magnitude < 5e-4f, $"{kv.Key} size {F(size)} expected {F(kv.Value.size)}");
                Check(Quaternion.Angle(t.localRotation, Quaternion.identity) < 0.01f && (t.localScale - Vector3.one).magnitude < tol,
                    $"{kv.Key} local transform un-rotated, un-scaled: pos {F(t.localPosition)} rot {F(t.localRotation.eulerAngles)} scale {F(t.localScale)}");
                var mat = t.GetComponent<Renderer>()?.sharedMaterial;
                Check(mat != null && AssetDatabase.GetAssetPath(mat) == MaterialPath(kv.Value.material),
                    $"{kv.Key} material {(mat != null ? AssetDatabase.GetAssetPath(mat) : "none")}");
                Check(mesh != null && mesh.colors32.Length == mesh.vertexCount && mesh.colors32.Any(c => c.r < 250),
                    $"{kv.Key} has baked AO vertex colours ({(mesh != null ? mesh.colors32.Length : 0)} colours, min r {(mesh != null && mesh.colors32.Length > 0 ? mesh.colors32.Min(c => c.r) : 0)})");
            }
            var pivot = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(c => c.name == "Pivot");
            if (pivot == null) Check(false, "Pivot exists");
            else
            {
                var p = root.InverseTransformPoint(pivot.position);
                Check((p - new Vector3(0.1f, 0.06f, 0.1f)).magnitude < 5e-4f, $"Pivot at {F(p)} expected (0.1000, 0.0600, 0.1000)");
                Check(Quaternion.Angle(pivot.localRotation, Quaternion.identity) < 0.01f && (pivot.localScale - Vector3.one).magnitude < tol,
                    $"Pivot un-rotated, un-scaled: rot {F(pivot.localRotation.eulerAngles)} scale {F(pivot.localScale)}");
            }
            var embedded = AssetDatabase.LoadAllAssetsAtPath(AxisTestPath).OfType<Material>().Select(m => m.name).ToList();
            Check(embedded.Count == 0, $"no embedded materials ({string.Join(", ", embedded)})");
            Check(root.GetComponentsInChildren<Collider>(true).Length == 0 && root.GetComponentsInChildren<Animator>(true).Length == 0, "no colliders, no animator");

            Debug.Log($"[Landfall] AxisTest {(ok ? "PASS" : "FAIL")} {AxisTestPath}\n{log}");
            if (!ok) throw new InvalidOperationException("AxisTest failed:\n" + log);
        }

        static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
        static string F(Vector3 v) => $"({v.x:F4}, {v.y:F4}, {v.z:F4})";
    }
}
