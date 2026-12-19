using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace Landfall.Editor.Tooling
{
    /// <summary>
    /// Writes Library/LandfallTypecheck/export.json: for every Landfall.* script assembly, the
    /// defines, reference DLLs and compiler options Unity uses, so tools/typecheck.sh can run
    /// csc on current sources without launching Unity. Runs after every domain reload (writes only
    /// when the content changed) and explicitly from tools/compile.sh via -executeMethod.
    /// </summary>
    public static class TypecheckExport
    {
        const string Prefix = "Landfall.";
        const string OutDir = "Library/LandfallTypecheck";
        const string OutFile = OutDir + "/export.json";

        [Serializable]
        class AssemblyInfo
        {
            public string name;
            public string asmdef;
            public string rootDir;
            public string[] extraRootDirs;
            public string[] landfallReferences;
            public string[] references;
            public string[] defines;
            public string langVersion;
            public bool allowUnsafe;
            public string[] additionalArgs;
            public int sourceFileCount;
        }

        [Serializable]
        class InputHash
        {
            public string path;
            public string sha1;
        }

        [Serializable]
        class ExportData
        {
            public int format = 1;
            public string unityVersion;
            public string projectPath;
            public InputHash[] inputs;
            public AssemblyInfo[] assemblies;
        }

        /// <summary>Entry point for -executeMethod. Logs and throws on failure so batch mode exits non-zero.</summary>
        public static void Export()
        {
            string written = Write(force: true);
            Debug.Log("[TypecheckExport] wrote " + written);
        }

        [InitializeOnLoadMethod]
        static void ExportOnLoad()
        {
            // Asset import worker processes also run this on their domain reloads, but see incomplete references
            // (no UnityEngine.TestRunner or Landfall.* for test assemblies); only the main editor may write the export.
            if (AssetDatabase.IsAssetImportWorkerProcess() || EditorApplication.isPlayingOrWillChangePlaymode)
                return;
            try
            {
                Write(force: false);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[TypecheckExport] export failed: " + e.Message);
            }
        }

        static string Write(bool force)
        {
            string project = Path.GetFullPath(Path.Combine(Application.dataPath, "..")).Replace('\\', '/');
            var data = new ExportData
            {
                unityVersion = Application.unityVersion,
                projectPath = project,
                inputs = HashInputs(project),
                assemblies = CompilationPipeline.GetAssemblies(AssembliesType.Editor)
                    .Where(a => a.name.StartsWith(Prefix, StringComparison.Ordinal))
                    .OrderBy(a => a.name, StringComparer.Ordinal)
                    .Select(a => Describe(a, project))
                    .ToArray(),
            };
            string json = JsonUtility.ToJson(data, true);
            string outPath = Path.Combine(project, OutFile);
            if (!force && File.Exists(outPath) && File.ReadAllText(outPath) == json)
                return outPath;
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            string tmp = outPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            if (File.Exists(outPath))
                File.Replace(tmp, outPath, null);
            else
                File.Move(tmp, outPath);
            return outPath;
        }

        static AssemblyInfo Describe(Assembly a, string project)
        {
            string asmdef = CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName(a.name) ?? "";
            string rootDir = asmdef.Length > 0 ? Path.GetDirectoryName(asmdef).Replace('\\', '/') : "";

            // Source folders owned through .asmref files: the nearest folder above a source file that
            // holds an .asmdef/.asmref, when that folder is not the asmdef folder itself.
            var extraRoots = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string src in a.sourceFiles)
            {
                string dir = Path.GetDirectoryName(src.Replace('\\', '/'))?.Replace('\\', '/');
                while (!string.IsNullOrEmpty(dir) && !OwnsSources(Path.Combine(project, dir)))
                    dir = Path.GetDirectoryName(dir)?.Replace('\\', '/');
                if (!string.IsNullOrEmpty(dir) && dir != rootDir)
                    extraRoots.Add(dir);
            }

            var landfallRefs = new List<string>();
            var refs = new List<string>();
            foreach (Assembly r in a.assemblyReferences)
            {
                if (r.name.StartsWith(Prefix, StringComparison.Ordinal))
                    landfallRefs.Add(r.name);
                else
                    refs.Add(Abs(r.outputPath, project));
            }
            refs.AddRange(a.compiledAssemblyReferences.Select(r => Abs(r, project)));

            ScriptCompilerOptions o = a.compilerOptions;
            return new AssemblyInfo
            {
                name = a.name,
                asmdef = asmdef,
                rootDir = rootDir,
                extraRootDirs = extraRoots.ToArray(),
                landfallReferences = landfallRefs.OrderBy(n => n, StringComparer.Ordinal).ToArray(),
                references = refs.Distinct().ToArray(),
                defines = a.defines,
                langVersion = string.IsNullOrEmpty(o.LanguageVersion) ? "9.0" : o.LanguageVersion,
                allowUnsafe = o.AllowUnsafeCode,
                additionalArgs = o.AdditionalCompilerArguments ?? new string[0],
                sourceFileCount = a.sourceFiles.Length,
            };
        }

        static bool OwnsSources(string dir) =>
            Directory.Exists(dir) && (Directory.GetFiles(dir, "*.asmdef").Length > 0 || Directory.GetFiles(dir, "*.asmref").Length > 0);

        static string Abs(string path, string project)
        {
            string p = path.Replace('\\', '/');
            return Path.IsPathRooted(p) ? p : project + "/" + p;
        }

        // Files whose change means the export is stale. tools/lib/typecheck.py computes the same list
        // and hashes; keep the two in step.
        static InputHash[] HashInputs(string project)
        {
            var list = new List<InputHash>();
            string assets = Path.Combine(project, "Assets");
            foreach (string f in Directory.GetFiles(assets, "*", SearchOption.AllDirectories))
            {
                string rel = f.Substring(project.Length + 1).Replace('\\', '/');
                string name = Path.GetFileName(f);
                if (!(name.EndsWith(".asmdef", StringComparison.Ordinal) || name.EndsWith(".asmref", StringComparison.Ordinal) || name == "csc.rsp"))
                    continue;
                if (rel.Split('/').Any(seg => seg.StartsWith(".", StringComparison.Ordinal) || seg.EndsWith("~", StringComparison.Ordinal)))
                    continue;
                list.Add(new InputHash { path = rel, sha1 = Sha1(File.ReadAllBytes(f)) });
            }
            foreach (string rel in new[] { "Packages/manifest.json", "Packages/packages-lock.json" })
            {
                string f = Path.Combine(project, rel);
                if (File.Exists(f))
                    list.Add(new InputHash { path = rel, sha1 = Sha1(File.ReadAllBytes(f)) });
            }
            string ps = Path.Combine(project, "ProjectSettings/ProjectSettings.asset");
            if (File.Exists(ps))
                list.Add(new InputHash { path = "ProjectSettings/ProjectSettings.asset#scriptingDefineSymbols", sha1 = Sha1(Encoding.UTF8.GetBytes(DefineBlock(File.ReadAllLines(ps)))) });
            return list.OrderBy(h => h.path, StringComparer.Ordinal).ToArray();
        }

        // The "scriptingDefineSymbols:" line plus the more-indented lines under it.
        static string DefineBlock(string[] lines)
        {
            var sb = new StringBuilder();
            int indent = -1;
            foreach (string raw in lines)
            {
                string line = raw.TrimEnd('\r');
                int ind = line.Length - line.TrimStart(' ').Length;
                if (indent < 0)
                {
                    if (line.TrimStart(' ').StartsWith("scriptingDefineSymbols:", StringComparison.Ordinal))
                    {
                        indent = ind;
                        sb.Append(line).Append('\n');
                    }
                }
                else if (ind > indent && line.Trim().Length > 0)
                    sb.Append(line).Append('\n');
                else
                    break;
            }
            return sb.ToString();
        }

        static string Sha1(byte[] bytes)
        {
            using (var sha = SHA1.Create())
                return string.Concat(sha.ComputeHash(bytes).Select(b => b.ToString("x2")));
        }
    }
}
