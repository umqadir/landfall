using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;

namespace Landfall.Core.Tests
{
    /// <summary>Locates files in the Fixtures folder next to the test sources.</summary>
    public static class FixturePath
    {
        /// <summary>Path of Fixtures/name beside the calling source file.</summary>
        public static string Of(string name, [CallerFilePath] string here = "") =>
            Path.Combine(Path.GetDirectoryName(here), "Fixtures", name);
    }

    /// <summary>Minimal tab-separated reader for fixture files.</summary>
    public static class Tsv
    {
        /// <summary>Tab-split rows of a file, skipping blank lines and lines starting with '#'.</summary>
        public static List<string[]> ReadRows(string path)
        {
            var rows = new List<string[]>();
            foreach (string line in File.ReadAllLines(path))
            {
                if (line.Trim().Length == 0 || line.StartsWith("#")) continue;
                rows.Add(line.Split('\t'));
            }
            return rows;
        }
    }
}
