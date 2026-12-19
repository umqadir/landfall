using UnityEditor;
using UnityEngine;

namespace Landfall.Editor
{
    /// <summary>
    /// Exits a batch-mode run with a code that tools/unity.sh can read back from the log. The editor is launched
    /// through LaunchServices so it stays in the background, and that launch does not pass on the process exit code.
    /// </summary>
    public static class BatchExit
    {
        public const string Marker = "[Landfall] exit code ";

        public static void Exit(int code)
        {
            Debug.Log(Marker + code);
            EditorApplication.Exit(code);
        }
    }
}
