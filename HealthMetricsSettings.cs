#if HEALTH_METRICS || UNITY_EDITOR
using System;
using System.IO;
using UnityEngine;

/// <summary>
/// What a project can change: the panel's colors, the frame budgets and the keys. Edited in Project Settings → K10 →
/// Health Metrics and kept in ProjectSettings/HealthMetrics.json, which builds with HEALTH_METRICS carry to
/// StreamingAssets (no asset in the project). Without the file, the values below.
/// </summary>
[Serializable]
internal sealed class HealthMetricsSettings
{
    public const string EDITOR_PATH = "ProjectSettings/HealthMetrics.json";
    public const string BUILD_FILE = "health_metrics.json";

    // appearance
    public Color background = new( 10 / 255f, 12 / 255f, 18 / 255f, .92f );
    public float seeThroughOpacity = .35f;
    public float scale = 1;
    public Color title = new( 240 / 255f, 196 / 255f, 60 / 255f );
    public Color accent = new( 225 / 255f, 30 / 255f, 40 / 255f );
    public Color text = new( 240 / 255f, 240 / 255f, 236 / 255f );
    public Color muted = new( 150 / 255f, 154 / 255f, 166 / 255f );
    public Color good = new( 70 / 255f, 210 / 255f, 110 / 255f );
    public Color warning = new( 240 / 255f, 196 / 255f, 60 / 255f );
    public Color bad = new( 235 / 255f, 75 / 255f, 75 / 255f );

    // budgets
    public int targetFps = 60;
    public int minimumFps = 30;
    public float hitchMs = 50;
    public float systemWarningMs = .5f;
    public float systemBadMs = 2;

    // keys
    public KeyCode panelKey = KeyCode.F3;
    public KeyCode detailsKey = KeyCode.F4;

    public float TargetMs => 1000f / Mathf.Max( 1, targetFps );
    public float MinimumMs => 1000f / Mathf.Max( 1, minimumFps );

    static HealthMetricsSettings current;
    public static HealthMetricsSettings Current
    {
        get
        {
            if( current != null ) return current;
            current = new HealthMetricsSettings();
            Load( current );
            return current;
        }
    }

    /// <summary>Read again on the next use.</summary>
    public static void Reload() => current = null;

    static void Load( HealthMetricsSettings into )
    {
        try
        {
            if( Application.isEditor )
            {
                if( File.Exists( EDITOR_PATH ) ) JsonUtility.FromJsonOverwrite( File.ReadAllText( EDITOR_PATH ), into );
                return;
            }
            var path = Path.Combine( Application.streamingAssetsPath, BUILD_FILE );
            if( !path.Contains( "://" ) )
            {
                if( File.Exists( path ) ) JsonUtility.FromJsonOverwrite( File.ReadAllText( path ), into );
                return;
            }
#if HEALTH_METRICS_WEB_REQUEST
            // Android and Web keep StreamingAssets behind a URL: the defaults show until the file arrives
            var request = UnityEngine.Networking.UnityWebRequest.Get( path );
            request.SendWebRequest().completed += _ =>
            {
                if( request.result == UnityEngine.Networking.UnityWebRequest.Result.Success )
                    JsonUtility.FromJsonOverwrite( request.downloadHandler.text, into );
                request.Dispose();
            };
#endif
        }
        catch( Exception e )
        {
            Debug.LogWarning( $"📊 <color=#FFD700>Health metrics</color> settings <color=#DC143C>not read</color>, using the defaults: {e.Message}" );
        }
    }
}
#endif
