using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Landfall.App;
using Landfall.Sky;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using UnityEngine.XR.Interaction.Toolkit.UI;
using Object = UnityEngine.Object;

namespace Landfall.Editor
{
    /// <summary>
    /// Regenerates Assets/Landfall/Scenes/Main.unity from scratch and makes it the only scene in Build Settings.
    /// -executeMethod Landfall.Editor.SceneBuilder.Build
    /// </summary>
    public static class SceneBuilder
    {
        public const string ScenePath = "Assets/Landfall/Scenes/Main.unity";
        public const string RigPrefabName = "XR Origin Hands (XR Rig)";
        public const string InputActionsName = "XRI Default Input Actions";
        public const float NearClip = 0.05f;
        public const float FarClip = 5000f;

        /// <summary>Reach of the Near-Far interactors' far ray: table things can be far-selected, the sky cannot.</summary>
        public const float FarCastDistance = 1.0f;

        // Sample script on the controller model object (Starter Assets); found by type name, the sample has no asmdef we reference.
        const string ControllerModelComponent = "ControllerAnimator";

        // Rig children that only serve teleport locomotion (the player stands; no locomotion at all).
        static readonly string[] s_TeleportObjects =
        {
            "Teleport Interactor", "Left Controller Teleport Stabilized Origin", "Right Controller Teleport Stabilized Origin",
        };

        // ControllerInputActionManager fields that drive teleport/turn/move.
        static readonly string[] s_LocomotionInputFields =
        {
            "m_TeleportInteractor", "m_TeleportMode", "m_TeleportModeCancel", "m_Turn", "m_SnapTurn", "m_Move",
        };

        public static void Build()
        {
            // NewScene unloads unused assets, so load the sample assets after it.
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var rigPrefab = FindAsset<GameObject>(RigPrefabName, "t:Prefab");
            var actions = FindAsset<InputActionAsset>(InputActionsName, "t:InputActionAsset");
            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = SkyRoot.PlaceholderAmbientColor;
            RenderSettings.fog = false;
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;

            var bootstrapGo = new GameObject("Bootstrap");
            var managerGo = new GameObject("XR Interaction Manager");
            var manager = managerGo.AddComponent<XRInteractionManager>();
            BuildEventSystem(actions);

            var rig = (GameObject)PrefabUtility.InstantiatePrefab(rigPrefab, scene);
            PrefabUtility.UnpackPrefabInstance(rig, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            rig.name = "XR Origin (XR Rig)";
            var removed = StripLocomotion(rig);

            var origin = rig.GetComponent<XROrigin>();
            origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Floor;
            var camera = origin.Camera;
            ConfigureCamera(camera);

            var modality = rig.GetComponent<XRInputModalityManager>();
            var cameraOffset = origin.CameraFloorOffsetObject.transform;
            var leftHand = BuildHandAnchor("Left Hand Anchor", cameraOffset, modality.leftController);
            var rightHand = BuildHandAnchor("Right Hand Anchor", cameraOffset, modality.rightController);

            WireInteractionManager(rig, manager);
            removed.AddRange(ConfigureInteractors(rig));
            var leftModel = FindControllerModel(modality.leftController);
            var rightModel = FindControllerModel(modality.rightController);

            var bootstrap = bootstrapGo.AddComponent<Bootstrap>();
            var so = new SerializedObject(bootstrap);
            so.FindProperty("m_Origin").objectReferenceValue = origin;
            so.FindProperty("m_HeadCamera").objectReferenceValue = camera;
            so.FindProperty("m_LeftHand").objectReferenceValue = leftHand;
            so.FindProperty("m_RightHand").objectReferenceValue = rightHand;
            so.FindProperty("m_InteractionManager").objectReferenceValue = manager;
            so.FindProperty("m_LeftController").objectReferenceValue = modality.leftController;
            so.FindProperty("m_RightController").objectReferenceValue = modality.rightController;
            so.FindProperty("m_LeftControllerModel").objectReferenceValue = leftModel;
            so.FindProperty("m_RightControllerModel").objectReferenceValue = rightModel;
            so.ApplyModifiedPropertiesWithoutUndo();

            Check(Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length == 1, "exactly one AudioListener");
            Check(Object.FindObjectsByType<LocomotionProvider>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length == 0, "no locomotion providers");
            Check(Object.FindObjectsByType<LocomotionMediator>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length == 0, "no locomotion mediator");

            ProjectSetup.EnsureFolder(Path.GetDirectoryName(ScenePath));
            var previous = File.Exists(ScenePath) ? File.ReadAllText(ScenePath) : null;
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new InvalidOperationException("Saving " + ScenePath + " failed.");
            // Unity numbers scene objects from instance IDs, which differ per run. When the new scene is the same
            // as the previous one up to that numbering, keep the previous file so a rebuild leaves git clean.
            bool unchanged = previous != null && Canonical(previous) == Canonical(File.ReadAllText(ScenePath));
            if (unchanged)
            {
                File.WriteAllText(ScenePath, previous);
                AssetDatabase.ImportAsset(ScenePath, ImportAssetOptions.ForceUpdate);
            }

            var buildScenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            if (EditorBuildSettings.scenes.Length != 1 || EditorBuildSettings.scenes[0].path != ScenePath || !EditorBuildSettings.scenes[0].enabled)
                EditorBuildSettings.scenes = buildScenes;
            AssetDatabase.SaveAssets();

            Debug.Log($"[Landfall] SceneBuilder.Build: {(unchanged ? "unchanged" : "wrote")} {ScenePath} (rig from {RigPrefabName}; removed: {string.Join(", ", removed)}).");
        }

        static void BuildEventSystem(InputActionAsset actions)
        {
            var go = new GameObject("EventSystem");
            go.AddComponent<EventSystem>();
            var module = go.AddComponent<XRUIInputModule>();
            var so = new SerializedObject(module);
            var references = AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(actions)).OfType<InputActionReference>().ToList();
            void Bind(string field, string action)
            {
                var id = actions.FindAction("XRI UI/" + action, true).id;
                var reference = references.FirstOrDefault(r => r.action != null && r.action.id == id)
                    ?? throw new InvalidOperationException($"No InputActionReference for XRI UI/{action} in {actions.name} (have: {string.Join(", ", references.Select(r => r.name))}).");
                so.FindProperty(field).objectReferenceValue = reference;
            }
            Bind("m_PointAction", "Point");
            Bind("m_LeftClickAction", "Click");
            Bind("m_MiddleClickAction", "MiddleClick");
            Bind("m_RightClickAction", "RightClick");
            Bind("m_ScrollWheelAction", "ScrollWheel");
            Bind("m_NavigateAction", "Navigate");
            Bind("m_SubmitAction", "Submit");
            Bind("m_CancelAction", "Cancel");
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static List<string> StripLocomotion(GameObject rig)
        {
            var removed = new List<string>();
            foreach (var mediator in rig.GetComponentsInChildren<LocomotionMediator>(true))
            {
                removed.Add(mediator.gameObject.name + " (all locomotion providers)");
                Object.DestroyImmediate(mediator.gameObject);
            }
            foreach (var t in rig.GetComponentsInChildren<Transform>(true).Where(t => s_TeleportObjects.Contains(t.name)).ToList())
            {
                removed.Add(t.parent.name + "/" + t.name);
                Object.DestroyImmediate(t.gameObject);
            }
            foreach (var p in rig.GetComponentsInChildren<LocomotionProvider>(true))
            {
                removed.Add(p.GetType().Name);
                Object.DestroyImmediate(p);
            }
            // The CharacterController only exists for the body transformer / locomotion.
            var cc = rig.GetComponent<CharacterController>();
            if (cc != null)
            {
                Object.DestroyImmediate(cc);
                removed.Add("CharacterController");
            }

            // Teleport/turn/move bindings on the sample's controller input managers.
            foreach (var mb in rig.GetComponentsInChildren<MonoBehaviour>(true).Where(m => m != null && m.GetType().Name == "ControllerInputActionManager"))
            {
                var so = new SerializedObject(mb);
                foreach (var f in s_LocomotionInputFields) so.FindProperty(f).objectReferenceValue = null;
                so.FindProperty("m_SmoothMotionEnabled").boolValue = false;
                so.FindProperty("m_SmoothTurnEnabled").boolValue = false;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            // Anything still pointing at a destroyed object: drop list entries, null single fields.
            foreach (var c in rig.GetComponentsInChildren<Component>(true).Where(c => c != null))
            {
                var so = new SerializedObject(c);
                var it = so.GetIterator();
                var arrayHoles = new List<(string array, int index)>();
                bool changed = false;
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                    if (it.objectReferenceValue != null || it.objectReferenceInstanceIDValue == 0) continue;
                    var path = it.propertyPath;
                    int bracket = path.LastIndexOf(".Array.data[", StringComparison.Ordinal);
                    if (bracket >= 0 && path.EndsWith("]"))
                    {
                        int start = bracket + ".Array.data[".Length;
                        arrayHoles.Add((path.Substring(0, bracket), int.Parse(path.Substring(start, path.Length - start - 1))));
                    }
                    else
                    {
                        it.objectReferenceValue = null;
                        changed = true;
                    }
                }
                foreach (var (array, index) in arrayHoles.OrderByDescending(h => h.index))
                {
                    var arr = so.FindProperty(array);
                    arr.GetArrayElementAtIndex(index).objectReferenceValue = null;
                    arr.DeleteArrayElementAtIndex(index);
                    changed = true;
                }
                if (changed)
                {
                    so.ApplyModifiedPropertiesWithoutUndo();
                    removed.Add($"dangling refs on {c.gameObject.name}/{c.GetType().Name}");
                }
            }
            return removed;
        }

        // We draw our own hair-thin pick line: XRI's ray/line visuals (and any reticles) are deactivated. The far ray is cut
        // to FarCastDistance so it reaches the chart table but not the sky. Near-Far, poke and hand interactors stay.
        static List<string> ConfigureInteractors(GameObject rig)
        {
            var changed = new List<string>();
            foreach (var visual in rig.GetComponentsInChildren<CurveVisualController>(true))
            {
                visual.gameObject.SetActive(false);
                changed.Add($"{visual.transform.parent.parent.name}/{visual.transform.parent.name}/{visual.name} (line visual, deactivated)");
            }
            foreach (var reticle in rig.GetComponentsInChildren<MonoBehaviour>(true).Where(m => m != null && m.GetType().Name.Contains("Reticle")))
            {
                reticle.gameObject.SetActive(false);
                changed.Add($"{reticle.name} (reticle, deactivated)");
            }
            int casters = 0;
            foreach (var caster in rig.GetComponentsInChildren<CurveInteractionCaster>(true))
            {
                var so = new SerializedObject(caster);
                so.FindProperty("m_CastDistance").floatValue = FarCastDistance;
                so.ApplyModifiedPropertiesWithoutUndo();
                casters++;
            }
            Check(casters >= 2, "Near-Far far casters found");
            changed.Add($"{casters} far casters limited to {FarCastDistance} m");
            // The chart-table instruments sit within one near-cast sphere of each other: rank near targets by the
            // closest point on their colliders (what the hand is touching), not by their pivots.
            int nearFar = 0;
            foreach (var interactor in rig.GetComponentsInChildren<NearFarInteractor>(true))
            {
                var so = new SerializedObject(interactor);
                so.FindProperty("m_NearCasterSortingStrategy").intValue = (int)NearFarInteractor.NearCasterSortingStrategy.ClosestPointOnCollider;
                so.ApplyModifiedPropertiesWithoutUndo();
                nearFar++;
            }
            Check(nearFar >= 2, "Near-Far interactors found");
            changed.Add($"{nearFar} Near-Far interactors sort near targets by closest point on collider");
            return changed;
        }

        static GameObject FindControllerModel(GameObject controller)
        {
            var model = controller.GetComponentsInChildren<MonoBehaviour>(true)
                .FirstOrDefault(m => m != null && m.GetType().Name == ControllerModelComponent);
            Check(model != null, $"{controller.name} has a {ControllerModelComponent} (controller model)");
            return model.gameObject;
        }

        // Point every interactor/interactable/group in the rig at the scene's manager instead of a runtime lookup.
        static void WireInteractionManager(GameObject rig, XRInteractionManager manager)
        {
            foreach (var c in rig.GetComponentsInChildren<MonoBehaviour>(true).Where(c => c != null))
            {
                var so = new SerializedObject(c);
                var p = so.FindProperty("m_InteractionManager");
                if (p == null || p.propertyType != SerializedPropertyType.ObjectReference) continue;
                p.objectReferenceValue = manager;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        static void ConfigureCamera(Camera camera)
        {
            camera.nearClipPlane = NearClip;
            camera.farClipPlane = FarClip;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = SkyRoot.PlaceholderSkyColor;
            camera.allowMSAA = true;
            camera.allowHDR = false;
            camera.gameObject.tag = "MainCamera";
            var data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
            data.antialiasing = AntialiasingMode.None;
            data.requiresDepthOption = CameraOverrideOption.UsePipelineSettings;
            data.requiresColorOption = CameraOverrideOption.UsePipelineSettings;
        }

        // A transform that is never deactivated and follows "XRI Left|Right/Position|Rotation": the controller's
        // grip pose when controllers are in use, the XRHandDevice pose when hands are tracked.
        static Transform BuildHandAnchor(string name, Transform parent, GameObject controller)
        {
            var source = controller.GetComponent<TrackedPoseDriver>();
            Check(source != null, $"{controller.name} has a TrackedPoseDriver");
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var driver = go.AddComponent<TrackedPoseDriver>();
            EditorUtility.CopySerialized(source, driver);
            return go.transform;
        }

        static readonly Regex s_DocHeader = new Regex(@"^--- !u!(\d+) &(-?\d+)( stripped)?\n", RegexOptions.Multiline);
        static readonly Regex s_LocalRef = new Regex(@"\{fileID: (-?\d+)\}");

        // Scene text with every local fileID replaced by a key derived from the hierarchy (root order, child
        // order, component order) and documents sorted by that key.
        static string Canonical(string text)
        {
            var headers = s_DocHeader.Matches(text);
            if (headers.Count == 0) return text;
            var docs = new Dictionary<string, (string cls, string body)>();
            for (int i = 0; i < headers.Count; i++)
            {
                int start = headers[i].Index + headers[i].Length;
                int end = i + 1 < headers.Count ? headers[i + 1].Index : text.Length;
                docs[headers[i].Groups[2].Value] = (headers[i].Groups[1].Value + headers[i].Groups[3].Value, text.Substring(start, end - start));
            }
            List<string> Refs(string body, string field) =>
                Regex.Match(body, field + @":\n((?:  - (?:component: )?\{fileID: -?\d+\}\n)*)").Groups[1].Value
                    .Split('\n').Select(l => s_LocalRef.Match(l)).Where(m => m.Success).Select(m => m.Groups[1].Value).ToList();

            var key = new Dictionary<string, string>();
            void Walk(string transform, string k)
            {
                key[transform] = k;
                var body = docs[transform].body;
                var go = Regex.Match(body, @"m_GameObject: \{fileID: (-?\d+)\}").Groups[1].Value;
                key[go] = k + "g";
                var components = Refs(docs[go].body, "m_Component");
                for (int j = 0; j < components.Count; j++)
                    if (components[j] != transform) key[components[j]] = k + "c" + j;
                var children = Refs(body, "m_Children");
                for (int j = 0; j < children.Count; j++) Walk(children[j], k + "." + j);
            }
            var sceneRoots = docs.Values.FirstOrDefault(d => d.cls == "1660057539").body;
            if (sceneRoots == null) return text;
            var roots = Refs(sceneRoots, "m_Roots");
            for (int j = 0; j < roots.Count; j++) Walk(roots[j], "r" + j);

            var sb = new StringBuilder(text.Substring(0, headers[0].Index));
            foreach (var d in docs.OrderBy(d => key.TryGetValue(d.Key, out var k) ? k : "~" + d.Key, StringComparer.Ordinal))
            {
                var id = key.TryGetValue(d.Key, out var k) ? k : d.Key;
                var body = s_LocalRef.Replace(d.Value.body, m => "{fileID: " + (key.TryGetValue(m.Groups[1].Value, out var r) ? r : m.Groups[1].Value) + "}");
                sb.Append("--- !u!").Append(d.Value.cls).Append(" &").Append(id).Append('\n').Append(body);
            }
            return sb.ToString();
        }

        static T FindAsset<T>(string name, string filter) where T : Object
        {
            var path = AssetDatabase.FindAssets($"\"{name}\" {filter}", new[] { "Assets/Samples" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => Path.GetFileNameWithoutExtension(p) == name)
                .OrderBy(p => p, StringComparer.Ordinal)
                .FirstOrDefault();
            if (path == null) throw new InvalidOperationException($"'{name}' not found under Assets/Samples; run Landfall.Editor.SampleImport.ImportAll.");
            return AssetDatabase.LoadAssetAtPath<T>(path);
        }

        static void Check(bool ok, string what)
        {
            if (!ok) throw new InvalidOperationException("SceneBuilder check failed: " + what);
        }
    }
}
