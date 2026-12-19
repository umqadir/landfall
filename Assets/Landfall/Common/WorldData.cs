using UnityEngine;

namespace Landfall.Common
{
    /// <summary>Asset references World needs at run time. One instance at Resources/Landfall/WorldData,
    /// written by Landfall.Common.Editor.WorldDataBuilder.Build.</summary>
    public sealed class WorldData : ScriptableObject
    {
        public const string ResourcePath = "Landfall/WorldData";
        public TextAsset BrightStars;   // Assets/Landfall/Data/bright_stars.txt (Core's catalog)
    }
}
