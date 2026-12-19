using System.Collections.Generic;
using Landfall.Common;
using Landfall.Play;
using Landfall.Sky;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit;
#if UNITY_ANDROID || UNITY_EDITOR
using UnityEngine.XR.OpenXR.Features.Meta;
#endif

namespace Landfall.App
{
    /// <summary>
    /// Composition root. References are wired by Landfall.Editor.SceneBuilder; nothing is looked up by name.
    /// Builds the Rig, installs Sky then Play, and on device requests 90 Hz and fixed foveated rendering.
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    public sealed class Bootstrap : MonoBehaviour
    {
        public const float TargetRefreshRateHz = 90f;

        /// <summary>XRDisplaySubsystem.foveatedRenderingLevel: 0 off, 1 max. 0.5 maps to Meta's "medium" level.</summary>
        public const float FoveationLevel = 0.5f;

        [SerializeField] XROrigin m_Origin;
        [SerializeField] Camera m_HeadCamera;
        [SerializeField] Transform m_LeftHand;
        [SerializeField] Transform m_RightHand;
        [SerializeField] XRInteractionManager m_InteractionManager;
        [SerializeField] GameObject m_LeftController;
        [SerializeField] GameObject m_RightController;
        [SerializeField] GameObject m_LeftControllerModel;
        [SerializeField] GameObject m_RightControllerModel;

        public static Bootstrap Instance { get; private set; }

        public Rig Rig { get; private set; }
        public SkyRoot Sky { get; private set; }
        public PlayRoot Play { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Instance = null;

        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogError("Bootstrap: a second Bootstrap was loaded; disabling it.", this);
                enabled = false;
                return;
            }
            Instance = this;

            Rig = new Rig(m_Origin, m_HeadCamera, m_LeftHand, m_RightHand, m_InteractionManager,
                m_LeftController, m_RightController, m_LeftControllerModel, m_RightControllerModel);
            Sky = SkyRoot.Install(Rig);
            Play = PlayRoot.Install(Rig);
        }

        void Start() => ConfigureDisplays();

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // Runs only when an XR display is actually running (on the headset). The macOS editor has no XR
        // display subsystem, so nothing happens and nothing is logged there.
        static void ConfigureDisplays()
        {
            var displays = new List<XRDisplaySubsystem>();
            SubsystemManager.GetSubsystems(displays);
            foreach (var display in displays)
            {
                if (!display.running) continue;
                display.foveatedRenderingFlags = XRDisplaySubsystem.FoveatedRenderingFlags.None; // fixed, not gaze
                display.foveatedRenderingLevel = FoveationLevel;
#if UNITY_ANDROID || UNITY_EDITOR
                if (Application.platform == RuntimePlatform.Android && !display.TryRequestDisplayRefreshRate(TargetRefreshRateHz))
                    Debug.LogWarning($"Bootstrap: display refused {TargetRefreshRateHz} Hz.");
#endif
            }
        }
    }
}
