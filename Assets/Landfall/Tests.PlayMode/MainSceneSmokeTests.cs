using System.Collections;
using System.Linq;
using Landfall.App;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;

namespace Landfall.PlayModeTests
{
    /// <summary>Main loads and runs with the simulator for 120 frames without logging an error, and the composition is intact.</summary>
    public sealed class MainSceneSmokeTests : MainSceneFixture
    {
        public const int FramesToRun = 120;

        // Built by SkyRoot.BuildPlaceholder; update this when the sky team replaces the placeholder deck.
        const string PlaceholderDeckName = "Deck (placeholder)";

        [UnityTest]
        public IEnumerator Main_RunsWithSimulator_WithoutErrors()
        {
            SpawnSimulator();
            yield return WaitForSimulatedDevices();
            int firstFrame = Time.frameCount;
            yield return WaitFrames(FramesToRun);

            Assert.That(Time.frameCount - firstFrame, Is.GreaterThanOrEqualTo(FramesToRun), "frames run");
            AssertNoErrorsLogged();
        }

        [UnityTest]
        public IEnumerator Bootstrap_BuildsRigAndInstallsRoots()
        {
            yield return WaitFrames(2);
            var bootstrap = Bootstrap.Instance;
            Assert.That(bootstrap, Is.Not.Null, "Bootstrap.Instance");

            var rig = bootstrap.Rig;
            Assert.That(rig, Is.Not.Null, "Bootstrap.Instance.Rig");
            Assert.That(rig.Origin, Is.Not.Null, "Rig.Origin");
            Assert.That(rig.HeadCamera, Is.Not.Null, "Rig.HeadCamera");
            Assert.That(rig.Head, Is.SameAs(rig.HeadCamera.transform), "Rig.Head is the head camera's transform");
            Assert.That(rig.LeftHand, Is.Not.Null, "Rig.LeftHand");
            Assert.That(rig.RightHand, Is.Not.Null, "Rig.RightHand");
            Assert.That(rig.LeftHand, Is.Not.SameAs(rig.RightHand), "Rig.LeftHand and Rig.RightHand are different transforms");
            Assert.That(rig.InteractionManager, Is.Not.Null, "Rig.InteractionManager");
            Assert.That(rig.Origin.Camera, Is.SameAs(rig.HeadCamera), "Rig.HeadCamera is the XR Origin's camera");

            Assert.That(bootstrap.Sky, Is.Not.Null, "Bootstrap.Sky (SkyRoot installed)");
            Assert.That(bootstrap.Sky.Rig, Is.SameAs(rig), "SkyRoot got the bootstrap's Rig");
            Assert.That(bootstrap.Play, Is.Not.Null, "Bootstrap.Play (PlayRoot installed)");
            Assert.That(bootstrap.Play.Rig, Is.SameAs(rig), "PlayRoot got the bootstrap's Rig");

            var deck = bootstrap.Sky.transform.Find(PlaceholderDeckName);
            Assert.That(deck, Is.Not.Null, $"'{PlaceholderDeckName}' under the Sky root");
            Assert.That(deck.gameObject.activeInHierarchy, Is.True, "placeholder deck is active");
            var deckRenderer = deck.GetComponent<Renderer>();
            Assert.That(deckRenderer != null && deckRenderer.sharedMaterial != null, Is.True, "placeholder deck has a renderer with a material");
        }

        [UnityTest]
        public IEnumerator Scene_HasOneListenerOneMainCameraAndNoLocomotion()
        {
            SpawnSimulator();
            yield return WaitForSimulatedDevices();
            yield return WaitFrames(2);

            var listeners = Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                .Where(l => l.enabled).ToArray();
            Assert.That(listeners.Length, Is.EqualTo(1), $"enabled AudioListeners: [{string.Join(", ", listeners.Select(l => l.name))}]");
            Assert.That(listeners[0].gameObject, Is.SameAs(Rig.HeadCamera.gameObject), "the AudioListener is on the head camera");

            var mainCameras = Camera.allCameras.Where(c => c.CompareTag("MainCamera")).ToArray();
            Assert.That(mainCameras.Length, Is.EqualTo(1), $"enabled cameras tagged MainCamera: [{string.Join(", ", mainCameras.Select(c => c.name))}]");
            Assert.That(Camera.main, Is.SameAs(Rig.HeadCamera), "Camera.main is the rig's head camera");

            Assert.That(Names<LocomotionProvider>(), Is.Empty, "LocomotionProvider components");
            Assert.That(Names<LocomotionMediator>(), Is.Empty, "LocomotionMediator components");
            Assert.That(Names<XRBodyTransformer>(), Is.Empty, "XRBodyTransformer components");
        }

        static string[] Names<T>() where T : Component =>
            Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                .Select(c => $"{c.GetType().Name} on '{c.name}'").ToArray();
    }
}
