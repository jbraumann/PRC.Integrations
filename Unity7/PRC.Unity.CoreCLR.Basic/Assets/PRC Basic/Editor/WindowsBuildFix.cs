using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace PrcBasic.Editor
{
    /// <summary>
    /// A workaround for Unity 7000.0.0a22, run after every Windows build. The build ships
    /// System.Diagnostics.DiagnosticSource.dll from another .NET than the rest of its runtime,
    /// and System.Net.Http, which gRPC uses, cannot start with it ("The type initializer for
    /// 'System.Net.Http.DiagnosticsHelper' threw an exception"): the build never reaches the
    /// server. This puts the runtime's own copy back. A build that already has it is left as it
    /// is, so this does nothing once Unity ships the right one.
    /// </summary>
    class WindowsBuildFix : IPostprocessBuildWithReport
    {
        const string Dll = "System.Diagnostics.DiagnosticSource.dll";

        public int callbackOrder => 0;

        public void OnPostprocessBuild(BuildReport report)
        {
            BuildTarget target = report.summary.platform;
            if (target != BuildTarget.StandaloneWindows && target != BuildTarget.StandaloneWindows64) return;

            string managed = Path.Combine(Path.GetDirectoryName(report.summary.outputPath), "Managed");
            string coreLib = Path.Combine(managed, "System.Private.CoreLib.dll");
            if (!File.Exists(coreLib)) return; // not a CoreCLR build

            // The runtimes the Windows build support brings, one per architecture. The build's
            // runtime is the one whose System.Private.CoreLib.dll the build carries.
            string runtimes = Path.Combine(BuildPipeline.GetPlaybackEngineDirectory(target, BuildOptions.None), "Variations", "CoreCLRShared");
            if (!Directory.Exists(runtimes)) return;
            long coreLibSize = new FileInfo(coreLib).Length;
            string runtime = Directory.GetDirectories(runtimes)
                .Select(folder => Path.Combine(folder, "CoreCLR", "lib"))
                .FirstOrDefault(lib => File.Exists(Path.Combine(lib, "System.Private.CoreLib.dll"))
                                       && new FileInfo(Path.Combine(lib, "System.Private.CoreLib.dll")).Length == coreLibSize);
            if (runtime == null || !File.Exists(Path.Combine(runtime, Dll))) return;

            string shipped = Path.Combine(managed, Dll);
            string own = Path.Combine(runtime, Dll);
            if (File.Exists(shipped) && File.ReadAllBytes(shipped).SequenceEqual(File.ReadAllBytes(own))) return;

            File.Copy(own, shipped, true);
            Debug.Log("[PRC Basic] The build's " + Dll + " replaced with its runtime's own copy (" + own + ").");
        }
    }
}
