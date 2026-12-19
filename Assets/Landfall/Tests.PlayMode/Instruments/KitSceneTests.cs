using System.Collections;
using System.Linq;
using System.Text.RegularExpressions;
using Landfall.Play;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Casters;
using UnityEngine.XR.Interaction.Toolkit.Interactors.Visuals;

namespace Landfall.PlayModeTests
{
    /// <summary>InstrumentsRoot composition and the Kit services in Main: hands, audio, materials, text, rig setup.</summary>
    public sealed class KitSceneTests : MainSceneFixture
    {
        [UnityTest]
        public IEnumerator InstrumentsRoot_InstallsKitServices()
        {
            yield return WaitFrames(2);
            var root = InstrumentsRoot.Instance;
            Assert.That(root, Is.Not.Null, "InstrumentsRoot.Instance");
            Assert.That(root.Rig, Is.SameAs(Rig));
            Assert.That(root.BoatRoot.position, Is.EqualTo(Vector3.zero), "phase A BoatRoot at the world origin");
            Assert.That(root.BoatRoot.rotation, Is.EqualTo(Quaternion.identity));
            Assert.That(root.Left.Side, Is.EqualTo(HandSide.Left));
            Assert.That(root.Right.Side, Is.EqualTo(HandSide.Right));
            Assert.That(root.Left.Anchor, Is.SameAs(Rig.LeftHand));
            Assert.That(root.Right.Anchor, Is.SameAs(Rig.RightHand));
            Assert.That(Rig.LeftControllerModel, Is.Not.Null, "Rig.LeftControllerModel wired by SceneBuilder");
            Assert.That(Rig.RightControllerModel, Is.Not.Null, "Rig.RightControllerModel wired by SceneBuilder");

            Assert.That(root.Audio, Is.Not.Null, "Audio");
            Assert.That(root.Audio.LoopCount, Is.EqualTo(InstrumentAudio.WaterBedPositions.Length), "water bed loops");
            foreach (InstrumentSound s in System.Enum.GetValues(typeof(InstrumentSound)))
                Assert.That(root.Audio.Clip(s).length, Is.GreaterThan(0f), $"{s} clip");

            var deck = Object.FindAnyObjectByType<Landfall.Sky.SkyRoot>().transform.Find("Deck (placeholder)");
            Assert.That(deck.GetComponent<Renderer>().enabled, Is.False, "placeholder deck hidden (temporary)");
            Assert.That(deck.GetComponent<Collider>().enabled, Is.False, "placeholder deck collider off (temporary)");
        }

        [UnityTest]
        public IEnumerator Materials_AllLoad_UnknownNameIsLoud()
        {
            yield return null;
            foreach (var name in InstrumentMaterials.Names)
            {
                var m = InstrumentMaterials.Get(name);
                Assert.That(m.name, Is.EqualTo(name));
                Assert.That(m.shader.name, Is.EqualTo("Landfall/Instruments/Surface"), name);
                Assert.That(m.shader.isSupported, Is.True, $"{name} shader supported");
            }
            Assert.That(InstrumentMaterials.Get(InstrumentMaterials.Glass).renderQueue, Is.EqualTo(3000), "glass is transparent");
            ExpectError(new Regex("unknown material name 'Brasss'"));
            var fallback = InstrumentMaterials.Get("Brasss");
            Assert.That(fallback, Is.Not.Null);
            Assert.That(fallback.GetColor(InstrumentMaterials.BaseColorId), Is.EqualTo(new Color(1f, 0f, 1f)), "magenta fallback");
        }

        [UnityTest]
        public IEnumerator KitText_CreatesTextMeshProLabelAtRunTime()
        {
            yield return null;
            var label = KitText.CreateLabel(InstrumentsRoot.Instance.BoatRoot, "Vega 38", 0.01f, Color.black, name: "Test label");
            yield return null;
            label.ForceMeshUpdate();
            Assert.That(label.font, Is.Not.Null, "font");
            Assert.That(label.textInfo.characterCount, Is.EqualTo(7));
            // Cap height of 'V' is about the requested 10 mm.
            var v = label.textInfo.characterInfo[0];
            Assert.That(v.topLeft.y - v.bottomLeft.y, Is.EqualTo(0.01f).Within(0.0015f), "cap height in metres");
            Object.Destroy(label.gameObject);
        }

        [UnityTest]
        public IEnumerator Rig_FarRayLimitedAndLineVisualsOff()
        {
            yield return null;
            var nearFar = Rig.Origin.GetComponentsInChildren<NearFarInteractor>(true);
            Assert.That(nearFar.Length, Is.GreaterThanOrEqualTo(4), "Near-Far interactors on both controllers and both hands");
            foreach (var i in nearFar)
                Assert.That(((CurveInteractionCaster)i.farInteractionCaster).castDistance, Is.EqualTo(1.0f).Within(1e-4f), $"{i.transform.parent.name} far ray reach");
            Assert.That(Rig.Origin.GetComponentsInChildren<CurveVisualController>(false).Where(c => c.isActiveAndEnabled), Is.Empty, "no active XRI line visuals");
        }
    }
}
