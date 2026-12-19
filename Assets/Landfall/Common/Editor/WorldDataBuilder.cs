using UnityEditor;
using UnityEngine;

namespace Landfall.Common.Editor
{
    /// <summary>Writes Assets/Landfall/Common/Resources/Landfall/WorldData.asset.
    /// tools/unity.sh -- -quit -executeMethod Landfall.Common.Editor.WorldDataBuilder.Build</summary>
    public static class WorldDataBuilder
    {
        public const string AssetPath = "Assets/Landfall/Common/Resources/Landfall/WorldData.asset";
        public const string BrightStarsPath = "Assets/Landfall/Data/bright_stars.txt";

        [MenuItem("Landfall/Build WorldData")]
        public static void Build()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Landfall/Common/Resources")) AssetDatabase.CreateFolder("Assets/Landfall/Common", "Resources");
            if (!AssetDatabase.IsValidFolder("Assets/Landfall/Common/Resources/Landfall")) AssetDatabase.CreateFolder("Assets/Landfall/Common/Resources", "Landfall");
            var data = AssetDatabase.LoadAssetAtPath<WorldData>(AssetPath);
            if (data == null)
            {
                data = ScriptableObject.CreateInstance<WorldData>();
                AssetDatabase.CreateAsset(data, AssetPath);
            }
            data.BrightStars = AssetDatabase.LoadAssetAtPath<TextAsset>(BrightStarsPath);
            if (data.BrightStars == null) throw new System.IO.FileNotFoundException(BrightStarsPath);
            EditorUtility.SetDirty(data);
            AssetDatabase.SaveAssets();
            Debug.Log("[Landfall] WorldData written: " + AssetPath);
        }
    }
}
