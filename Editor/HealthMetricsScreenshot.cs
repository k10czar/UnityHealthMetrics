using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>
/// K10 → 📊 Health Metrics → 📸 README screenshot: opens a floating window that draws the game's panel on a made-up
/// game, grabs what its view drew and saves it where the README points (Documentation~/health-metrics-panel.png beside
/// this library; Unity skips folders ending in ~). Nothing of this project or computer is shown. Take it again after
/// changing the panel.
/// </summary>
public sealed class HealthMetricsScreenshot : EditorWindow
{
    public const string FILE = "Documentation~/health-metrics-panel.png";
    // the panel's 1080p layout, with the margin it keeps from the screen's corner
    const float WIDTH = 580;

    HealthMetricsPanelView view;
    HealthMetricsSnapshot data;
    float height;
    int frames;

    [MenuItem( "K10/📊 Health Metrics/📸 README screenshot" )]
    static void Take()
    {
        var window = CreateInstance<HealthMetricsScreenshot>();
        window.titleContent = new GUIContent( "📊 Health Metrics" );
        window.ShowUtility();
        window.data = Mock();
        // 40 of margin around the panel
        window.height = 40 + HealthMetricsPanelView.Height( window.data.rows.Count );
        window.position = new Rect( 80, 80, WIDTH, window.height );
        EditorApplication.update += window.Tick;
    }

    void OnGUI()
    {
        if( data == null || Event.current.type != EventType.Repaint ) return;
        view ??= new HealthMetricsPanelView();
        EditorGUI.DrawRect( new Rect( 0, 0, position.width, position.height ), new Color( .17f, .19f, .23f ) );
        // the numbers as an English page shows them (1.28 GB, not 1,28 GB)
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        // the default settings: the README does not show this project's
        try { view.Draw( data, new HealthMetricsSettings(), HealthMetricsPanelView.Mode.Solid, true, 1 ); }
        finally { CultureInfo.CurrentCulture = culture; }
    }

    // some editor frames first, so the window has painted before it is read
    void Tick()
    {
        Repaint();
        if( ++frames < 20 ) return;
        EditorApplication.update -= Tick;
        try { Save( Capture() ); }
        finally { Close(); }
    }

    internal static HealthMetricsSnapshot Mock()
    {
        var data = new HealthMetricsSnapshot
        {
            label = "1.4.2 (26120718BU-7f3)",
            fps = 118, avgMs = 8.47f, peakMs = 19.8f,
            used = 1310L << 20, mono = 214L << 20, reserved = 1740L << 20,
            hitches = 2, worstMs = 64,
            history = new float[240],
            timingAvailable = true,
            cpuMain = 5.1, cpuMainPeak = 9.8, cpuRender = 2.4, cpuRenderPeak = 4.1, gpu = 7.9, gpuPeak = 12.6,
        };
        var random = new System.Random( 7 );
        for( int i = 0; i < data.history.Length; i++ ) data.history[i] = 7.2f + (float)random.NextDouble() * 3;
        // a few spikes, so the graph shows its three colors
        data.history[41] = 21; data.history[96] = 44; data.history[97] = 19; data.history[183] = 25;

        void Row( string name, double ms, double peak, int calls, bool part = false, bool idle = false ) =>
            data.rows.Add( new HealthMetricsSnapshot.Row { name = name, ms = ms, peak = peak, calls = calls, part = part, idle = idle } );
        Row( "Enemies.Update", 2.31, 4.8, 64 );
        Row( "Enemies.Pathfinding", 1.42, 3.6, 64, part: true );
        Row( "Enemies.Animation", .61, .94, 64, part: true );
        Row( "Crowd.LateUpdate", 1.18, 1.72, 1 );
        Row( "Player.FixedUpdate", .742, 1.31, 8 );
        Row( "Audio.Mix", .318, .66, 1 );
        Row( "Weather.Update", .127, .212, 1 );
        Row( "Hud.Update", .064, .118, 1 );
        Row( "Save.Autosave", .041, 6.2, 0, idle: true );
        return data;
    }

    // what the window's own view drew (GUIView.GrabPixels, internal): other windows over it are never read, unlike
    // reading the screen
    Texture2D Capture()
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var parent = typeof( EditorWindow ).GetField( "m_Parent", flags )?.GetValue( this );
        var grab = parent?.GetType().GetMethod( "GrabPixels", flags, null, new[] { typeof( RenderTexture ), typeof( Rect ) }, null );
        if( grab == null ) throw new System.InvalidOperationException( "📸 This Unity version has no GUIView.GrabPixels: the screenshot needs another way" );

        var scale = EditorGUIUtility.pixelsPerPoint;
        var width = Mathf.RoundToInt( position.width * scale );
        var rows = Mathf.RoundToInt( position.height * scale );
        var target = new RenderTexture( width, rows, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear );
        var previous = RenderTexture.active;
        try
        {
            grab.Invoke( parent, new object[] { target, new Rect( 0, 0, width, rows ) } );
            RenderTexture.active = target;
            var texture = new Texture2D( width, rows, TextureFormat.RGB24, false );
            texture.ReadPixels( new Rect( 0, 0, width, rows ), 0, 0 );
            // the view comes upside down: flip its rows
            var pixels = texture.GetPixels32();
            var flipped = new Color32[pixels.Length];
            for( int y = 0; y < rows; y++ ) System.Array.Copy( pixels, y * width, flipped, ( rows - 1 - y ) * width, width );
            texture.SetPixels32( flipped );
            texture.Apply();
            return texture;
        }
        finally
        {
            RenderTexture.active = previous;
            DestroyImmediate( target );
        }
    }

    void Save( Texture2D texture )
    {
        var script = MonoScript.FromScriptableObject( this );
        var editor = Path.GetDirectoryName( AssetDatabase.GetAssetPath( script ) );
        var path = Path.Combine( Path.GetDirectoryName( editor ), FILE ).Replace( '\\', '/' );
        Directory.CreateDirectory( Path.GetDirectoryName( path ) );
        File.WriteAllBytes( path, texture.EncodeToPNG() );
        Debug.Log( $"📸 <color=#FFD700>Health Metrics</color> screenshot <color=#87CEFA>{texture.width}x{texture.height}</color> saved to <color=#FFD700>{path}</color>" );
        DestroyImmediate( texture );
    }
}
