using Landfall.Common;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace Landfall.Play
{
    /// <summary>
    /// Root of the hand-held and deck instruments (sextant, chronometer, pointing, sky grab, boat). Owner: instruments
    /// team. Composition only: it creates the shared Kit services and then installs each feature with one line.
    /// Features read <see cref="Rig"/>, <see cref="BoatRoot"/>, <see cref="Left"/>, <see cref="Right"/> and
    /// <see cref="Audio"/> from here and build everything under <see cref="BoatRoot"/>.
    /// </summary>
    public sealed class InstrumentsRoot : MonoBehaviour
    {
        /// <summary>The installed root, or null before Install / after destruction. One per scene.</summary>
        public static InstrumentsRoot Instance { get; private set; }

        public Rig Rig { get; private set; }

        /// <summary>The boat frame (P2.1): deck floor y = 0, player at the origin facing +Z (the stern). This is
        /// World.BoatRoot.</summary>
        public Transform BoatRoot { get; private set; }

        /// <summary>The player's left hand (controller or tracked hand).</summary>
        public HandInput Left { get; private set; }

        /// <summary>The player's right hand (controller or tracked hand).</summary>
        public HandInput Right { get; private set; }

        /// <summary>Synthesised instrument sounds and the water bed.</summary>
        public InstrumentAudio Audio { get; private set; }

        /// <summary>The boxed chronometer on the chart table.</summary>
        public ChronometerDevice Chronometer { get; private set; }

        /// <summary>The hand-held sextant (ISextant).</summary>
        public ISextant Sextant { get; private set; }

        /// <summary>The hand on one side.</summary>
        public HandInput Hand(HandSide side) => side == HandSide.Left ? Left : Right;

        /// <summary>The hand an XRI interactor belongs to, or null (e.g. gaze).</summary>
        public HandInput HandFor(IXRInteractor interactor) =>
            Left != null && Left.Owns(interactor) ? Left : Right != null && Right.Owns(interactor) ? Right : null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Instance = null;

        public static InstrumentsRoot Install(Rig rig, Transform parent)
        {
            var go = new GameObject("Instruments");
            go.transform.SetParent(parent, false);
            var root = go.AddComponent<InstrumentsRoot>();
            root.Rig = rig;
            Instance = root;

            root.BoatRoot = World.Instance.BoatRoot;
            InstrumentLighting.ResetToDefaults();
            root.Left = HandInput.Create(rig, HandSide.Left, go.transform);
            root.Right = HandInput.Create(rig, HandSide.Right, go.transform);
            root.Audio = InstrumentAudio.Install(root);
            root.Audio.StartWaterBed(root.BoatRoot);

            HidePlaceholderDeck();

            // Features: one line each, e.g. root.Boat = BoatDeck.Install(root);
            Boat.Install(root);
            root.Chronometer = ChronometerDevice.Install(root);
            SkyPointing.Install(root);
            root.Sextant = SextantDevice.Install(root);

            KitDebug.Install(root);
            return root;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // TEMPORARY (until the sky team removes its placeholder deck): our deck replaces SkyRoot's cube, whose top face
        // sits at y = 0 like ours. Hide its renderer and collider; the object stays (SkyRoot is not ours to edit).
        static void HidePlaceholderDeck()
        {
            var sky = FindAnyObjectByType<Landfall.Sky.SkyRoot>();
            var deck = sky != null ? sky.transform.Find("Deck (placeholder)") : null;
            if (deck == null) return;
            foreach (var r in deck.GetComponents<Renderer>()) r.enabled = false;
            foreach (var c in deck.GetComponents<Collider>()) c.enabled = false;
        }
    }
}
