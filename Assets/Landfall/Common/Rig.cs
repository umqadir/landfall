using System;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;

namespace Landfall.Common
{
    /// <summary>The player rig as seen by feature roots. Built once by the App bootstrap.</summary>
    public sealed class Rig
    {
        public XROrigin Origin { get; }

        /// <summary>Main camera transform.</summary>
        public Transform Head { get; }

        /// <summary>Follows the left controller grip pose, or the tracked left hand when hands are in use.</summary>
        public Transform LeftHand { get; }

        /// <summary>Follows the right controller grip pose, or the tracked right hand when hands are in use.</summary>
        public Transform RightHand { get; }

        public XRInteractionManager InteractionManager { get; }

        public Camera HeadCamera { get; }

        /// <summary>XRI's left controller object (interactors, haptic player, controller model). Deactivated by XRI
        /// while hands are tracked. Null when the rig has none.</summary>
        public GameObject LeftController { get; }

        /// <summary>XRI's right controller object (interactors, haptic player, controller model), or null.</summary>
        public GameObject RightController { get; }

        /// <summary>The visible left controller model under <see cref="LeftController"/>, or null.</summary>
        public GameObject LeftControllerModel { get; }

        /// <summary>The visible right controller model under <see cref="RightController"/>, or null.</summary>
        public GameObject RightControllerModel { get; }

        public Rig(XROrigin origin, Camera headCamera, Transform leftHand, Transform rightHand, XRInteractionManager interactionManager,
            GameObject leftController = null, GameObject rightController = null, GameObject leftControllerModel = null, GameObject rightControllerModel = null)
        {
            Origin = origin != null ? origin : throw new ArgumentNullException(nameof(origin));
            HeadCamera = headCamera != null ? headCamera : throw new ArgumentNullException(nameof(headCamera));
            LeftHand = leftHand != null ? leftHand : throw new ArgumentNullException(nameof(leftHand));
            RightHand = rightHand != null ? rightHand : throw new ArgumentNullException(nameof(rightHand));
            InteractionManager = interactionManager != null ? interactionManager : throw new ArgumentNullException(nameof(interactionManager));
            Head = headCamera.transform;
            LeftController = leftController;
            RightController = rightController;
            LeftControllerModel = leftControllerModel;
            RightControllerModel = rightControllerModel;
        }
    }
}
