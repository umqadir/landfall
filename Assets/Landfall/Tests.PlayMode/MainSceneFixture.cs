using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Landfall.App;
using Landfall.Common;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;
using Object = UnityEngine.Object;

namespace Landfall.PlayModeTests
{
    /// <summary>
    /// Base class for PlayMode tests that run against the real Main scene.
    /// <para>Before each test: starts capturing errors/exceptions/asserts from <see cref="Application.logMessageReceived"/>,
    /// then loads Main (by name, as in a player build) and waits for <see cref="Bootstrap.Instance"/>.</para>
    /// <para>After each test: destroys the simulator if one was spawned and fails the test if anything at error level
    /// or above was logged that the test did not announce with <see cref="ExpectError"/>.</para>
    /// <para>The Test Runner suppresses XRI's automatic simulator, so tests that need simulated XR devices call
    /// <see cref="SpawnSimulator"/>.</para>
    /// </summary>
    public abstract class MainSceneFixture
    {
        public const string MainSceneName = "Main";

        /// <summary>Default limit for <see cref="WaitUntil"/>, in real seconds.</summary>
        public const float DefaultTimeoutSeconds = 10f;

        /// <summary>Simulator prefab from XRI's "XR Interaction Simulator" sample (found by name, any XRI version folder).</summary>
        public const string SimulatorPrefabName = "XR Interaction Simulator";

        readonly List<string> m_UnexpectedErrors = new List<string>();
        readonly List<Regex> m_ExpectedErrors = new List<Regex>();

        protected static Rig Rig => Bootstrap.Instance != null ? Bootstrap.Instance.Rig : null;

        /// <summary>The simulator spawned by <see cref="SpawnSimulator"/> in this test, or null.</summary>
        protected XRInteractionSimulator Simulator { get; private set; }

        [UnitySetUp]
        public IEnumerator LoadMainScene()
        {
            m_UnexpectedErrors.Clear();
            m_ExpectedErrors.Clear();
            Application.logMessageReceived += OnLogMessage;

            var load = SceneManager.LoadSceneAsync(MainSceneName, LoadSceneMode.Single);
            Assert.That(load, Is.Not.Null, $"Scene '{MainSceneName}' could not be loaded; is it in Build Settings?");
            while (!load.isDone) yield return null;
            yield return null; // let Start() run on the scene's objects

            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(MainSceneName), "active scene after loading Main");
            Assert.That(Bootstrap.Instance, Is.Not.Null, "Bootstrap.Instance after loading Main");
        }

        [UnityTearDown]
        public IEnumerator CheckLogAndCleanUp()
        {
            if (Simulator != null)
            {
                Object.Destroy(Simulator.gameObject); // its device lifecycle manager removes the simulated devices
                Simulator = null;
                yield return null;
            }
            Application.logMessageReceived -= OnLogMessage;
            AssertNoErrorsLogged();
        }

        /// <summary>Fails with the text of every error, exception or assert logged since the test started.</summary>
        protected void AssertNoErrorsLogged()
        {
            if (m_UnexpectedErrors.Count == 0) return;
            Assert.Fail($"{m_UnexpectedErrors.Count} error(s) logged during the test:\n" + string.Join("\n", m_UnexpectedErrors));
        }

        /// <summary>Announces one error/exception the test provokes on purpose: tells both this fixture's capture and
        /// the Test Framework's <see cref="LogAssert"/> not to fail on the first message matching <paramref name="pattern"/>.</summary>
        protected void ExpectError(Regex pattern)
        {
            m_ExpectedErrors.Add(pattern);
            LogAssert.Expect(LogType.Error, pattern);
        }

        void OnLogMessage(string message, string stackTrace, LogType type)
        {
            if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
            int expected = m_ExpectedErrors.FindIndex(p => p.IsMatch(message));
            if (expected >= 0)
            {
                m_ExpectedErrors.RemoveAt(expected);
                return;
            }
            var where = stackTrace?.Split('\n').FirstOrDefault(l => l.Trim().Length > 0);
            m_UnexpectedErrors.Add($"  [{type}] {message}" + (string.IsNullOrEmpty(where) ? "" : $"\n      at {where.Trim()}"));
        }

        /// <summary>Instantiates XRI's interaction simulator in Main, as XRI does in normal editor play, and returns it.
        /// Follow with <c>yield return WaitForSimulatedDevices()</c>.</summary>
        protected XRInteractionSimulator SpawnSimulator()
        {
            Assert.That(Simulator, Is.Null, "SpawnSimulator called twice in one test");
            var prefab = LoadSimulatorPrefab();
            var instance = Object.Instantiate(prefab);
            instance.name = prefab.name;
            Simulator = instance.GetComponent<XRInteractionSimulator>();
            Assert.That(Simulator, Is.Not.Null, $"'{prefab.name}' has no XRInteractionSimulator component");
            return Simulator;
        }

        /// <summary>Waits until the simulator has added the simulated HMD and both controllers to the Input System.</summary>
        protected IEnumerator WaitForSimulatedDevices()
        {
            yield return WaitUntil(() => SimulatedController(right: false) != null && SimulatedController(right: true) != null
                                         && InputSystem.GetDevice<XRSimulatedHMD>() != null,
                "simulated HMD and left/right controllers in the Input System");
        }

        /// <summary>The simulated left or right controller device, or null when the simulator has not added it.</summary>
        protected static XRSimulatedController SimulatedController(bool right) =>
            InputSystem.GetDevice<XRSimulatedController>(right ? UnityEngine.InputSystem.CommonUsages.RightHand : UnityEngine.InputSystem.CommonUsages.LeftHand);

        /// <summary>
        /// Stops the simulator from writing controller state every frame (its Update would overwrite queued state),
        /// so the test can drive the simulated controllers with <see cref="QueueControllerState"/>. The simulated
        /// devices stay in the Input System; the rig keeps reading them through its normal input actions.
        /// </summary>
        protected void TakeOverSimulatedControllers()
        {
            Assert.That(Simulator, Is.Not.Null, "call SpawnSimulator first");
            Simulator.enabled = false;
        }

        /// <summary>
        /// Queues an Input System state event on a simulated controller: a tracked pose in the XR Origin's tracking
        /// space (metres, relative to the Camera Offset object) and the grip. Processed in the next input update,
        /// i.e. before the next frame's Update; wait at least one frame before checking its effect.
        /// </summary>
        protected static void QueueControllerState(XRSimulatedController controller, Vector3 trackingPosition, Quaternion rotation, bool gripPressed)
        {
            var state = new XRSimulatedControllerState();
            state.Reset();
            state.isTracked = true;
            state.trackingState = (int)(InputTrackingState.Position | InputTrackingState.Rotation);
            state.devicePosition = trackingPosition;
            state.deviceRotation = rotation;
            state.grip = gripPressed ? 1f : 0f;
            state.WithButton(ControllerButton.GripButton, gripPressed);
            InputSystem.QueueStateEvent(controller, state);
        }

        /// <summary>Full state of one simulated controller for <see cref="QueueController(XRSimulatedController, SimulatedControllerInput)"/>.
        /// Positions and rotations are in tracking space (relative to the XR Origin's Camera Offset).</summary>
        public struct SimulatedControllerInput
        {
            public Vector3 Position;
            public Quaternion Rotation;
            public float Grip, Trigger;
            public Vector2 Thumbstick;
            public bool PrimaryButton, SecondaryButton, ThumbstickClick;
            /// <summary>Grip/trigger button bits; null derives them from the analogue value (pressed at 0.5 and above).</summary>
            public bool? GripButton, TriggerButton;

            public static SimulatedControllerInput At(Vector3 trackingPosition, Quaternion rotation) =>
                new SimulatedControllerInput { Position = trackingPosition, Rotation = rotation };
        }

        /// <summary>Queues a complete simulated controller state (pose, grip, trigger, thumbstick, face buttons, stick
        /// click) as one Input System state event; see <see cref="QueueControllerState"/> for timing.</summary>
        protected static void QueueController(XRSimulatedController controller, SimulatedControllerInput input)
        {
            var state = new XRSimulatedControllerState();
            state.Reset();
            state.isTracked = true;
            state.trackingState = (int)(InputTrackingState.Position | InputTrackingState.Rotation);
            state.devicePosition = input.Position;
            state.deviceRotation = input.Rotation;
            state.grip = input.Grip;
            state.trigger = input.Trigger;
            state.primary2DAxis = input.Thumbstick;
            state.WithButton(ControllerButton.GripButton, input.GripButton ?? input.Grip >= 0.5f);
            state.WithButton(ControllerButton.TriggerButton, input.TriggerButton ?? input.Trigger >= 0.5f);
            state.WithButton(ControllerButton.PrimaryButton, input.PrimaryButton);
            state.WithButton(ControllerButton.SecondaryButton, input.SecondaryButton);
            state.WithButton(ControllerButton.Primary2DAxisClick, input.ThumbstickClick);
            InputSystem.QueueStateEvent(controller, state);
        }

        /// <summary>Shorthand: queues pose, grip and trigger values (buttons follow the values) and the rest as given.</summary>
        protected static void QueueController(XRSimulatedController controller, Vector3 trackingPosition, Quaternion rotation,
            float grip = 0f, float trigger = 0f, Vector2 thumbstick = default, bool primary = false, bool secondary = false, bool thumbstickClick = false)
        {
            QueueController(controller, new SimulatedControllerInput
            {
                Position = trackingPosition, Rotation = rotation, Grip = grip, Trigger = trigger, Thumbstick = thumbstick,
                PrimaryButton = primary, SecondaryButton = secondary, ThumbstickClick = thumbstickClick,
            });
        }

        /// <summary>World pose to tracking space (the XR Origin's Camera Offset), for placing simulated controllers.</summary>
        protected static Pose WorldToTracking(Vector3 worldPosition, Quaternion worldRotation)
        {
            var space = Rig.Origin.CameraFloorOffsetObject.transform;
            return new Pose(space.InverseTransformPoint(worldPosition), Quaternion.Inverse(space.rotation) * worldRotation);
        }

        protected static IEnumerator WaitFrames(int frames)
        {
            for (int i = 0; i < frames; i++) yield return null;
        }

        /// <summary>Yields frames until <paramref name="condition"/> holds; fails the test after <paramref name="timeoutSeconds"/> real seconds.</summary>
        protected static IEnumerator WaitUntil(Func<bool> condition, string description, float timeoutSeconds = DefaultTimeoutSeconds)
        {
            float start = Time.realtimeSinceStartup;
            int frames = 0;
            while (!condition())
            {
                if (Time.realtimeSinceStartup - start > timeoutSeconds)
                    Assert.Fail($"Timed out after {timeoutSeconds:F0} s ({frames} frames) waiting for: {description}");
                frames++;
                yield return null;
            }
        }

        static GameObject LoadSimulatorPrefab()
        {
#if UNITY_EDITOR
            var prefabs = UnityEditor.AssetDatabase.FindAssets($"\"{SimulatorPrefabName}\" t:Prefab")
                .Select(UnityEditor.AssetDatabase.GUIDToAssetPath)
                .Where(p => System.IO.Path.GetFileNameWithoutExtension(p) == SimulatorPrefabName)
                .Select(UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>)
                .Where(go => go != null && go.GetComponent<XRInteractionSimulator>() != null)
                .ToList();
            Assert.That(prefabs, Has.Count.EqualTo(1),
                $"expected one '{SimulatorPrefabName}' prefab (XRI sample 'XR Interaction Simulator') in the project");
            return prefabs[0];
#else
            Assert.Ignore("The XR Interaction Simulator prefab is loaded through the AssetDatabase; these tests run in the editor only.");
            return null;
#endif
        }
    }
}
