using System.IO;
using System.Linq;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

/// <summary>
/// Carries ProjectSettings/HealthMetrics.json into the StreamingAssets of builds that measure, without putting
/// anything in the project's Assets.
/// </summary>
public sealed class HealthMetricsBuildSettings : BuildPlayerProcessor
{
    public override void PrepareForBuild( BuildPlayerContext context )
    {
        // this assembly compiles with the active profile's defines; a script's build may add its own
#if !HEALTH_METRICS
        if( context.BuildPlayerOptions.extraScriptingDefines?.Contains( HealthMetrics.DEFINE ) != true ) return;
#endif
        if( File.Exists( HealthMetricsSettings.EDITOR_PATH ) )
            context.AddAdditionalPathToStreamingAssets( Path.GetFullPath( HealthMetricsSettings.EDITOR_PATH ), HealthMetricsSettings.BUILD_FILE );
    }
}
