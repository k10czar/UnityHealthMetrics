using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Profile;
using UnityEditor.Compilation;
using UnityEngine;

/// <summary>
/// Project Settings → K10 → 📊 Health Metrics: the colors, budgets, keys and pad chords of this project's panel, with a preview of
/// it on the made-up game of the README screenshot. Saved on every change (HealthMetricsSettings).
/// The preview sits on the left and the fields on the right, half and half until the preview reaches its full size
/// (the panel as on a 1080p screen, times the scale); the fields take what is left. A narrow page stacks them, the
/// preview on top and shrunk to the page's width.
/// On top, whether the panel runs: the active build profile (or, without one, the platform's Player Settings) defines
/// HEALTH_METRICS or not, with a button to add or remove it there.
/// </summary>
static class HealthMetricsSettingsProvider
{
    // the panel and its margin, as HealthMetricsPanelView draws it at scale 1
    const float PREVIEW_WIDTH = 580;
    const float GAP = 16;
    // below it, the fields stack under the preview
    const float MIN_FIELDS_WIDTH = 300;

    static HealthMetricsPanelView view;
    static HealthMetricsSnapshot mock;
    // the page's width, measured on a repaint and used from the next layout on, so both passes lay out the same; when the
    // page shrinks, the last layout's columns hold it wide for a few repaints, each one narrower
    static float measuredWidth, width;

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
        var full = GUILayoutUtility.GetRect( 0, 0, GUILayout.ExpandWidth( true ) );
        if( Event.current.type == EventType.Repaint && !Mathf.Approximately( full.width, measuredWidth ) )
        {
            measuredWidth = full.width;
            SettingsService.RepaintAllSettingsWindow();
        }
        if( Event.current.type == EventType.Layout ) width = measuredWidth;

        Status();

        var s = HealthMetricsSettings.Current;
        var previewMax = PREVIEW_WIDTH * s.scale;
        var side = Mathf.Min( previewMax, ( width - GAP ) / 2 );
        var stacked = width - GAP - side < MIN_FIELDS_WIDTH;

        if( stacked )
        {
            Preview( s, Mathf.Min( previewMax, width ) );
            Fields( s, width );
            return;
        }

        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.BeginVertical( GUILayout.Width( side ) );
        Preview( s, side );
        EditorGUILayout.EndVertical();
        GUILayout.Space( GAP );
        EditorGUILayout.BeginVertical();
        Fields( s, width - GAP - side );
        EditorGUILayout.EndVertical();
        EditorGUILayout.EndHorizontal();
    }

    // the active build profile, or none: then the platform's Player Settings hold the defines
    static BuildProfile ActiveProfile => BuildProfile.GetActiveBuildProfile();
    static NamedBuildTarget ActiveTarget => NamedBuildTarget.FromBuildTargetGroup( BuildPipeline.GetBuildTargetGroup( EditorUserBuildSettings.activeBuildTarget ) );

    static bool Defines( string[] defines ) => defines != null && defines.Contains( HealthMetrics.DEFINE );
    static bool PlayerSettingsDefine => Defines( PlayerSettings.GetScriptingDefineSymbols( ActiveTarget ).Split( ';' ) );

    const bool COMPILED =
#if HEALTH_METRICS
        true;
#else
        false;
#endif

    // a profile's defines add to the Player Settings' ones
    static void Status()
    {
        var profile = ActiveProfile;
        var where = profile != null ? $"{profile.name} (the active build profile)" : $"the {ActiveTarget.TargetName} Player Settings (no build profile is active)";
        var inProfile = profile != null && Defines( profile.scriptingDefines );
        var inPlayerSettings = PlayerSettingsDefine;
        var on = inProfile || inPlayerSettings;

        EditorGUILayout.Space( 4 );
        if( on && COMPILED )
            EditorGUILayout.HelpBox( $"✅ Running: {where} defines {HealthMetrics.DEFINE}" + ( inProfile || profile == null ? "" : " (in the Player Settings)" ) + ". The panel and the report are in play mode and in this profile's builds.", MessageType.Info );
        else if( on )
            EditorGUILayout.HelpBox( $"⏳ {where} defines {HealthMetrics.DEFINE}: it runs once the scripts recompile.", MessageType.Info );
        else
        {
            var measured = OtherProfilesThatMeasure();
            EditorGUILayout.HelpBox( $"⚠️ Not running: {where} does not define {HealthMetrics.DEFINE}, so the panel and the report are left out of play mode and of its builds, at no cost." +
                ( measured.Length > 0 ? $" Profiles that measure: {string.Join( ", ", measured )}." : "" ), MessageType.Warning );
        }

        EditorGUILayout.BeginHorizontal();
        GUILayout.FlexibleSpace();
        var name = profile != null ? profile.name : $"{ActiveTarget.TargetName} Player Settings";
        // only where it is: a define in the Player Settings is removed there, not in the profile
        if( !on && GUILayout.Button( $"Add {HealthMetrics.DEFINE} to {name}", GUILayout.MinWidth( 0 ) ) ) SetDefine( profile, true );
        if( inProfile && GUILayout.Button( $"Remove it from {name}", GUILayout.MinWidth( 0 ) ) ) SetDefine( profile, false );
        if( inPlayerSettings && profile == null && GUILayout.Button( $"Remove it from {name}", GUILayout.MinWidth( 0 ) ) ) SetDefine( null, false );
        EditorGUILayout.EndHorizontal();
    }

    static string[] OtherProfilesThatMeasure() => AssetDatabase.FindAssets( "t:BuildProfile" )
        .Select( guid => AssetDatabase.LoadAssetAtPath<BuildProfile>( AssetDatabase.GUIDToAssetPath( guid ) ) )
        .Where( p => p != null && Defines( p.scriptingDefines ) )
        .Select( p => p.name )
        .ToArray();

    static void SetDefine( BuildProfile profile, bool on )
    {
        if( profile != null )
        {
            var defines = ( profile.scriptingDefines ?? new string[0] ).Where( d => d != HealthMetrics.DEFINE ).ToList();
            if( on ) defines.Add( HealthMetrics.DEFINE );
            profile.scriptingDefines = defines.ToArray();
            EditorUtility.SetDirty( profile );
            AssetDatabase.SaveAssetIfDirty( profile );
        }
        else
        {
            var target = ActiveTarget;
            var defines = PlayerSettings.GetScriptingDefineSymbols( target ).Split( ';' ).Where( d => d.Length > 0 && d != HealthMetrics.DEFINE ).ToList();
            if( on ) defines.Add( HealthMetrics.DEFINE );
            PlayerSettings.SetScriptingDefineSymbols( target, string.Join( ";", defines ) );
        }
        CompilationPipeline.RequestScriptCompilation();
        GUIUtility.ExitGUI();
    }

    static void Fields( HealthMetricsSettings s, float columnWidth )
    {
        var labelWidth = EditorGUIUtility.labelWidth;
        EditorGUIUtility.labelWidth = Mathf.Clamp( columnWidth * .45f, 120, 200 );
        EditorGUI.BeginChangeCheck();

        Header( "🎨 Appearance" );
        s.background = EditorGUILayout.ColorField( new GUIContent( "Background" ), s.background, true, false, false );
        s.opacity = EditorGUILayout.Slider( new GUIContent( "Opacity", "How much the panel hides the game behind it: low to keep the game in view, 1 for solid" ), s.opacity, 0, 1 );
        s.scale = EditorGUILayout.Slider( new GUIContent( "Scale", "On top of the scaling with the screen's height" ), s.scale, .5f, 2 );
        s.title = Color( "Title", s.title );
        s.accent = Color( "Accent stripe", s.accent );
        s.text = Color( "Text", s.text );
        s.muted = Color( "Muted text", s.muted );
        s.good = Color( "Good", s.good );
        s.warning = Color( "Warning", s.warning );
        s.bad = Color( "Bad", s.bad );

        Header( "⏱️ Budgets" );
        s.targetFps = Mathf.Max( 1, EditorGUILayout.DelayedIntField( new GUIContent( "Target FPS", "Frames inside it show as good" ), s.targetFps ) );
        s.minimumFps = Mathf.Clamp( EditorGUILayout.DelayedIntField( new GUIContent( "Minimum FPS", "Frames below it show as bad" ), s.minimumFps ), 1, s.targetFps );
        s.hitchMs = Mathf.Max( 1, EditorGUILayout.DelayedFloatField( new GUIContent( "Hitch (ms)", "A longer frame counts as a hitch" ), s.hitchMs ) );
        s.stutterRatio = Mathf.Max( 1.1f, EditorGUILayout.DelayedFloatField( new GUIContent( "Stutter (× usual)", "A frame this many times the usual one is a stutter, logged to stutters_*.csv" ), s.stutterRatio ) );
        s.stutterMinMs = Mathf.Max( 0, EditorGUILayout.DelayedFloatField( new GUIContent( "Stutter at least (ms)", "And at least this much over the usual frame" ), s.stutterMinMs ) );
        s.systemWarningMs = Mathf.Max( 0, EditorGUILayout.DelayedFloatField( new GUIContent( "System warning (ms)", "One system's cost per frame" ), s.systemWarningMs ) );
        s.systemBadMs = Mathf.Max( s.systemWarningMs, EditorGUILayout.DelayedFloatField( new GUIContent( "System bad (ms)", "One system's cost per frame" ), s.systemBadMs ) );

        Header( "⌨️ Keys" );
        var keysParts = s.KeysHaveParts;
        EditorGUILayout.BeginHorizontal();
        s.panelKey = (KeyCode)EditorGUILayout.EnumPopup( PanelLabel( keysParts ), s.panelKey );
        if( !keysParts && SmallButton( ADD_PARTS ) ) s.detailsKey = KeyCode.F4;
        EditorGUILayout.EndHorizontal();
        if( keysParts )
        {
            EditorGUILayout.BeginHorizontal();
            s.detailsKey = (KeyCode)EditorGUILayout.EnumPopup( PARTS_LABEL, s.detailsKey );
            if( SmallButton( REMOVE_PARTS ) ) s.detailsKey = KeyCode.None;
            EditorGUILayout.EndHorizontal();
        }
        Note( WayNote( keysParts ) );

        Pad( s );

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
    }

    const int CHORD_SLOTS = 3;

    static readonly string[] PAD_BUTTONS = HealthMetricsSettings.PAD_BUTTONS;
    static readonly string[] PAD_LABELS = HealthMetricsSettings.PAD_LABELS;

    // the old input manager's joystick buttons, named as Windows (XInput) numbers them
    const int JOYSTICK_BUTTONS = 20;
    static readonly string[] XINPUT = HealthMetricsSettings.XINPUT;
    static string[] joystickLabels;
    static string[] JoystickLabels
    {
        get
        {
            if( joystickLabels != null ) return joystickLabels;
            joystickLabels = new string[JOYSTICK_BUTTONS + 1];
            joystickLabels[0] = "—";
            for( int i = 0; i < JOYSTICK_BUTTONS; i++ )
                joystickLabels[i + 1] = i < XINPUT.Length ? $"{i} · {XINPUT[i]}" : $"Button {i}";
            return joystickLabels;
        }
    }

    // both inputs are shown; the one the project does not read is grayed out, saying why
    static void Pad( HealthMetricsSettings s )
    {
        Header( "🎮 Pad" );
        EditorGUILayout.LabelField( "Hold every button of a chord; it fires when the last one goes down. The panel's hints show the pad's chords once a pad button was the last thing pressed. Xbox names: on PlayStation A is Cross, Y Triangle, LB L1, View Share, Menu Options.", EditorStyles.wordWrappedMiniLabel );

        var inputSystem = HealthMetricsSettings.InputSystemOn;
        var inputManager = HealthMetricsSettings.InputManagerOn;
        if( inputSystem && inputManager )
            s.inputSource = (HealthMetricsSettings.InputSource)EditorGUILayout.Popup( new GUIContent( "Read from", "The project has both inputs on (Active Input Handling: Both): the panel reads one" ),
                (int)s.inputSource, new[] { "Input System", "Input Manager (old)" } );

        SubHeader( "Input System" );
        using( new EditorGUI.DisabledScope( !s.ReadsInputSystem ) )
        {
            var parts = HealthMetricsSettings.Bound( s.detailsPad );
            s.panelPad = PadChord( PanelLabel( parts ), s.panelPad, parts ? null : ADD_PARTS, out var add );
            if( add ) s.detailsPad = new[] { "Select" };
            if( parts )
            {
                s.detailsPad = PadChord( PARTS_LABEL, s.detailsPad, REMOVE_PARTS, out var remove );
                if( remove ) s.detailsPad = new string[0];
            }
            Note( WayNote( parts ) );
        }
        if( !inputSystem ) Note( "Works once the Input System package is installed and Player Settings → Active Input Handling includes it." );
        else if( !s.ReadsInputSystem ) Note( "Not used: the panel reads the Input Manager (Read from, above)." );

        SubHeader( "Input Manager (old)" );
        using( new EditorGUI.DisabledScope( !s.ReadsInputManager ) )
        {
            var parts = HealthMetricsSettings.Bound( s.detailsJoystick );
            s.panelJoystick = JoystickChord( PanelLabel( parts ), s.panelJoystick, parts ? null : ADD_PARTS, out var add );
            if( add ) s.detailsJoystick = new[] { KeyCode.JoystickButton6 };
            if( parts )
            {
                s.detailsJoystick = JoystickChord( PARTS_LABEL, s.detailsJoystick, REMOVE_PARTS, out var remove );
                if( remove ) s.detailsJoystick = new KeyCode[0];
            }
            Note( WayNote( parts ) );
        }
        if( !inputManager ) Note( "Works once Player Settings → Active Input Handling includes the Input Manager (old)." );
        else if( !s.ReadsInputManager ) Note( "Not used: the panel reads the Input System (Read from, above)." );
        else Note( "Button numbers change with the platform: the names beside them are Windows' (XInput)." );
    }

    // the panel's button cycles alone; a parts button, added with +, makes it show and hide
    static readonly GUIContent ADD_PARTS = new( "+", "Add a parts button: this one then shows and hides the panel, the new one shows its parts while it shows" );
    static readonly GUIContent REMOVE_PARTS = new( "−", "Remove the parts button: the panel's button then cycles hidden → panel → panel with its parts → hidden" );
    static readonly GUIContent PARTS_LABEL = new( "Parts (while shown)", "Shows and hides the probes' parts; read only while the panel shows" );

    static GUIContent PanelLabel( bool hasParts ) => hasParts
        ? new GUIContent( "Show / hide", "Shows and hides the panel" )
        : new GUIContent( "🔁 Cycle", "Hidden → panel → panel with its parts → hidden" );

    static string WayNote( bool hasParts ) => hasParts
        ? "Two buttons: the first shows and hides the panel, the second shows its parts while it shows (− for one button)."
        : "One button cycles: hidden → panel → panel with its parts → hidden (+ for a parts button).";

    static bool SmallButton( GUIContent content ) => GUILayout.Button( content, EditorStyles.miniButton, GUILayout.Width( 22 ) );

    static string[] PadChord( GUIContent label, string[] chord, GUIContent button, out bool clicked )
    {
        var slots = Slots( chord, "" );
        clicked = ChordRow( label, button, i =>
        {
            var at = Mathf.Max( 0, System.Array.IndexOf( PAD_BUTTONS, slots[i] ) );
            slots[i] = PAD_BUTTONS[EditorGUILayout.Popup( at, PAD_LABELS, GUILayout.MinWidth( 40 ) )];
        } );
        return slots;
    }

    static KeyCode[] JoystickChord( GUIContent label, KeyCode[] chord, GUIContent button, out bool clicked )
    {
        var slots = Slots( chord, KeyCode.None );
        clicked = ChordRow( label, button, i =>
        {
            var button = slots[i] - KeyCode.JoystickButton0;
            var at = button >= 0 && button < JOYSTICK_BUTTONS ? button + 1 : 0;
            at = EditorGUILayout.Popup( at, JoystickLabels, GUILayout.MinWidth( 40 ) );
            slots[i] = at == 0 ? KeyCode.None : KeyCode.JoystickButton0 + ( at - 1 );
        } );
        return slots;
    }

    static T[] Slots<T>( T[] chord, T empty )
    {
        var slots = new T[CHORD_SLOTS];
        for( int i = 0; i < CHORD_SLOTS; i++ ) slots[i] = chord != null && i < chord.Length ? chord[i] : empty;
        return slots;
    }

    static bool ChordRow( GUIContent label, GUIContent button, System.Action<int> slot )
    {
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.PrefixLabel( label );
        for( int i = 0; i < CHORD_SLOTS; i++ ) slot( i );
        var clicked = button != null && SmallButton( button );
        EditorGUILayout.EndHorizontal();
        return clicked;
    }

    static void SubHeader( string title )
    {
        EditorGUILayout.Space( 2 );
        EditorGUILayout.LabelField( title, EditorStyles.miniBoldLabel );
    }

    static void Note( string text ) => EditorGUILayout.LabelField( text, EditorStyles.wordWrappedMiniLabel );

    static void Header( string title )
    {
        EditorGUILayout.Space();
        EditorGUILayout.LabelField( title, EditorStyles.boldLabel );
    }

    static Color Color( string label, Color value ) => EditorGUILayout.ColorField( label, value );

    // the panel, at the project's opacity, over a TV test card, shrunk to the width it is given
    static void Preview( HealthMetricsSettings settings, float previewWidth )
    {
        Header( "👁️ Preview (made-up numbers)" );
        if( previewWidth < 1 ) return;
        view ??= new HealthMetricsPanelView();
        mock ??= HealthMetricsScreenshot.Mock();
        var height = ( 40 + HealthMetricsPanelView.Height( mock.rows.Count ) ) * previewWidth / PREVIEW_WIDTH;
        var at = GUILayoutUtility.GetRect( 0, height, GUILayout.ExpandWidth( true ), GUILayout.MaxWidth( previewWidth ) );
        if( Event.current.type != EventType.Repaint ) return;
        var scale = at.width / PREVIEW_WIDTH;
        GUI.BeginGroup( at );
        TestCard( new Rect( 0, 0, at.width, at.height ) );
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try { view.Draw( mock, settings, true, scale ); }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            GUI.EndGroup();
        }
    }

    static readonly UnityEngine.Color[] BARS =
    {
        new( .75f, .75f, .75f ), new( .75f, .75f, 0 ), new( 0, .75f, .75f ), new( 0, .75f, 0 ),
        new( .75f, 0, .75f ), new( .75f, 0, 0 ), new( 0, 0, .75f ),
    };
    static readonly UnityEngine.Color BLACK = new( .075f, .075f, .075f );

    // SMPTE color bars: every bright color behind the text, and the near-blacks at the bottom for the dark scenes
    static void TestCard( Rect r )
    {
        var bar = r.width / 7;
        var top = r.height * .67f;
        var middle = r.height * .08f;
        for( int i = 0; i < 7; i++ )
        {
            EditorGUI.DrawRect( new Rect( r.x + i * bar, r.y, bar + 1, top ), BARS[i] );
            // the reversed strip: blue, black, magenta, black, cyan, black, gray
            EditorGUI.DrawRect( new Rect( r.x + i * bar, r.y + top, bar + 1, middle ), i % 2 == 1 ? BLACK : BARS[6 - i] );
        }

        // -I, white, +Q, black, then the near-blacks (below, at and above black), black
        var y = r.y + top + middle;
        var h = r.yMax - y;
        var x = r.x;
        void Block( float bars, UnityEngine.Color color )
        {
            EditorGUI.DrawRect( new Rect( x, y, bar * bars + 1, h ), color );
            x += bar * bars;
        }
        Block( 1.25f, new( 0, .13f, .3f ) );
        Block( 1.25f, UnityEngine.Color.white );
        Block( 1.25f, new( .2f, 0, .42f ) );
        Block( 1.25f, BLACK );
        Block( 1 / 3f, new( .035f, .035f, .035f ) );
        Block( 1 / 3f, BLACK );
        Block( 1 / 3f, new( .115f, .115f, .115f ) );
        Block( 1, BLACK );
    }
}
