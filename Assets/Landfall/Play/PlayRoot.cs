using Landfall.Common;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// Root of everything the player handles. Only composes the team roots; feature code lives under
    /// Instruments/, Desk/ and (phase 3) Voyage/. Do not add feature code here.
    /// </summary>
    public sealed class PlayRoot : MonoBehaviour
    {
        public Rig Rig { get; private set; }
        public InstrumentsRoot Instruments { get; private set; }
        public DeskRoot Desk { get; private set; }

        public static PlayRoot Install(Rig rig)
        {
            var go = new GameObject("Play");
            var root = go.AddComponent<PlayRoot>();
            root.Rig = rig;
            root.Instruments = InstrumentsRoot.Install(rig, go.transform);
            root.Desk = DeskRoot.Install(rig, go.transform);
            Voyage.Install(root);
            return root;
        }
    }
}
