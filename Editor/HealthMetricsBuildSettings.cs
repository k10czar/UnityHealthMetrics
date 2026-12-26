using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

/// <summary>
/// Carries ProjectSettings/HealthMetrics.json into the StreamingAssets of builds that measure, without putting
/// anything in the project's Assets. It also turns Player Settings → Frame Timing Stats on for the length of such a
/// build (a release player reports no CPU/GPU times without it) and puts it back afterwards, so a project's other
/// builds keep their own setting. A build that dies before the end is repaired when the editor next loads scripts.
/// </summary>
public sealed class HealthMetricsBuildSettings : BuildPlayerProcessor, IPostprocessBuildWithReport
{
    // what the setting was before the build; a file, so it outlives a crashed editor
    const string RESTORE = "Library/HealthMetricsFrameTimingStats.txt";

    public int callbackOrder => 0;

    [InitializeOnLoadMethod]
    static void RepairAfterAbortedBuild()
    {
        if( BuildPipeline.isBuildingPlayer ) return;
        EditorApplication.delayCall += Restore;
    }

    static void Restore()
    {
        if( BuildPipeline.isBuildingPlayer ) return;
        PutBack();
    }

    // the build's own steps call this one: Unity still reports a build in progress while they run
    static void PutBack()
    {
        if( !File.Exists( RESTORE ) ) return;
        PlayerSettings.enableFrameTimingStats = File.ReadAllText( RESTORE ).Trim() == "1";
        File.Delete( RESTORE );
    }

    public void OnPostprocessBuild( BuildReport report ) => PutBack();

    public override void PrepareForBuild( BuildPlayerContext context )
    {
        // a failed earlier build may have left the setting on
        PutBack();
        // this assembly compiles with the active profile's defines; a script's build may add its own
#if !HEALTH_METRICS
        if( context.BuildPlayerOptions.extraScriptingDefines?.Contains( HealthMetrics.DEFINE ) != true ) return;
#endif
        if( !File.Exists( RESTORE ) && !PlayerSettings.enableFrameTimingStats )
        {
            File.WriteAllText( RESTORE, "0" );
            PlayerSettings.enableFrameTimingStats = true;
            // a build that fails skips its last step: this runs once the editor is free again
            EditorApplication.delayCall += Restore;
        }
        if( File.Exists( HealthMetricsSettings.EDITOR_PATH ) )
            context.AddAdditionalPathToStreamingAssets( Path.GetFullPath( HealthMetricsSettings.EDITOR_PATH ), HealthMetricsSettings.BUILD_FILE );
    }
}
