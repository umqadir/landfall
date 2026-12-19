using System.Linq;
using UnityEditor;
using UnityEditor.PackageManager.UI;
using UnityEngine;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace Landfall.Editor
{
    /// <summary>
    /// Imports the package samples the project uses into Assets/Samples (already-imported ones are skipped).
    /// Run with -executeMethod Landfall.Editor.SampleImport.ImportAll; the next editor start compiles them.
    /// TMP Essential Resources were imported once with the editor's -importPackage flag (AssetDatabase.ImportPackage
    /// is deferred and does not complete before -quit in batch mode).
    /// </summary>
    public static class SampleImport
    {
        public const string XriPackage = "com.unity.xr.interaction.toolkit";
        public const string HandsPackage = "com.unity.xr.hands";

        public static void ImportAll()
        {
            int n = 0;
            n += Import(HandsPackage, "HandVisualizer");
            n += Import(XriPackage, "Starter Assets", "Hands Interaction Demo", "XR Interaction Simulator");
            AssetDatabase.Refresh();
            Debug.Log($"[Landfall] SampleImport: {n} import(s) done.");
        }

        static int Import(string package, params string[] displayNames)
        {
            var info = PackageInfo.FindForAssetPath("Packages/" + package);
            if (info == null) throw new System.InvalidOperationException($"Package {package} is not installed.");
            var samples = Sample.FindByPackage(package, info.version).ToList();
            int n = 0;
            foreach (var name in displayNames)
            {
                var sample = samples.FirstOrDefault(s => s.displayName == name);
                if (string.IsNullOrEmpty(sample.displayName))
                    throw new System.InvalidOperationException($"Sample '{name}' not found in {package} {info.version}.");
                if (sample.isImported) continue;
                if (!sample.Import(Sample.ImportOptions.HideImportWindow))
                    throw new System.InvalidOperationException($"Importing sample '{name}' from {package} failed.");
                Debug.Log($"[Landfall] Imported sample {package} / {name} -> {sample.importPath}");
                n++;
            }
            return n;
        }
    }
}
