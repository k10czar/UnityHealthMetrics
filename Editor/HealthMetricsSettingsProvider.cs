using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEngine;
using Mode = HealthMetricsPanelView.Mode;

/// <summary>
/// Project Settings → K10 → 📊 Health Metrics: the colors, budgets and keys of this project's panel, with a preview of
/// it on the made-up game of the README screenshot. Saved on every change (HealthMetricsSettings).
/// </summary>
static class HealthMetricsSettingsProvider
{
    static HealthMetricsPanelView view;
    static HealthMetricsSnapshot mock;
    static bool seeThrough;

    [SettingsProvider]
    static SettingsProvider Create() => new( "Project/K10/Health Metrics", SettingsScope.Project )
    {
        label = "📊 Health Metrics",
        keywords = new[] { "health", "metrics", "panel", "fps", "performance", "hitch" },
        // the file may have changed on disk (a pull)
        activateHandler = ( _, _ ) => HealthMetricsSettings.Reload(),
        guiHandler = _ => Draw(),
    };

    static void Draw()
    {
        var s = HealthMetricsSettings.Current;
        var labelWidth = EditorGUIUtility.labelWidth;
        EditorGUIUtility.labelWidth = 200;
        EditorGUI.BeginChangeCheck();

        Header( "Appearance" );
        s.background = Color( "Background", s.background );
        s.seeThroughOpacity = EditorGUILayout.Slider( "See-through opacity", s.seeThroughOpacity, 0, 1 );
        s.scale = EditorGUILayout.Slider( new GUIContent( "Scale", "On top of the scaling with the screen's height" ), s.scale, .5f, 2 );
        s.title = Color( "Title", s.title );
        s.accent = Color( "Accent stripe", s.accent );
        s.text = Color( "Text", s.text );
        s.muted = Color( "Muted text", s.muted );
        s.good = Color( "Good", s.good );
        s.warning = Color( "Warning", s.warning );
        s.bad = Color( "Bad", s.bad );

        Header( "Budgets" );
        s.targetFps = Mathf.Max( 1, EditorGUILayout.DelayedIntField( new GUIContent( "Target FPS", "Frames inside it show as good" ), s.targetFps ) );
        s.minimumFps = Mathf.Clamp( EditorGUILayout.DelayedIntField( new GUIContent( "Minimum FPS", "Frames below it show as bad" ), s.minimumFps ), 1, s.targetFps );
        s.hitchMs = Mathf.Max( 1, EditorGUILayout.DelayedFloatField( new GUIContent( "Hitch (ms)", "A longer frame counts as a hitch" ), s.hitchMs ) );
        s.systemWarningMs = Mathf.Max( 0, EditorGUILayout.DelayedFloatField( new GUIContent( "System warning (ms)", "One system's cost per frame" ), s.systemWarningMs ) );
        s.systemBadMs = Mathf.Max( s.systemWarningMs, EditorGUILayout.DelayedFloatField( new GUIContent( "System bad (ms)", "One system's cost per frame" ), s.systemBadMs ) );

        Header( "Keys" );
        s.panelKey = (KeyCode)EditorGUILayout.EnumPopup( "Show the panel", s.panelKey );
        s.detailsKey = (KeyCode)EditorGUILayout.EnumPopup( "Show the parts", s.detailsKey );

        if( EditorGUI.EndChangeCheck() ) File.WriteAllText( HealthMetricsSettings.EDITOR_PATH, JsonUtility.ToJson( s, true ) );
        EditorGUIUtility.labelWidth = labelWidth;

        EditorGUILayout.Space();
        if( GUILayout.Button( "Restore defaults", GUILayout.Width( 160 ) ) )
        {
            // no file means the defaults
            File.Delete( HealthMetricsSettings.EDITOR_PATH );
            HealthMetricsSettings.Reload();
            GUIUtility.keyboardControl = 0;
        }

        Preview( HealthMetricsSettings.Current );
    }

    static void Header( string title )
    {
        EditorGUILayout.Space();
        EditorGUILayout.LabelField( title, EditorStyles.boldLabel );
    }

    static Color Color( string label, Color value ) => EditorGUILayout.ColorField( label, value );

    // at 100%: the scale setting is not applied here
    static void Preview( HealthMetricsSettings settings )
    {
        Header( "Preview (made-up numbers)" );
        seeThrough = EditorGUILayout.Toggle( "See-through", seeThrough );
        view ??= new HealthMetricsPanelView();
        mock ??= HealthMetricsScreenshot.Mock();
        var at = GUILayoutUtility.GetRect( 580, 40 + HealthMetricsPanelView.Height( mock.rows.Count ), GUILayout.ExpandWidth( false ) );
        if( Event.current.type != EventType.Repaint ) return;
        GUI.BeginGroup( at );
        // stripes of a bright "game" behind, to judge the see-through mode
        for( int i = 0; i * 58 < at.width; i++ )
            EditorGUI.DrawRect( new Rect( i * 58, 0, 58, at.height ), i % 2 == 0 ? new UnityEngine.Color( .28f, .45f, .30f ) : new UnityEngine.Color( .55f, .52f, .42f ) );
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try { view.Draw( mock, settings, seeThrough ? Mode.Clear : Mode.Solid, true, 1 ); }
        finally { CultureInfo.CurrentCulture = culture; }
        GUI.EndGroup();
    }
}
