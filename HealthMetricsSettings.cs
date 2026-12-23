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
    // the panel's color; how much of the game shows through it is the opacity, set once for the game (its alpha is unused)
    public Color background = new( 10 / 255f, 12 / 255f, 18 / 255f );
    public float opacity = .35f;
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
    // a stutter: a frame this many times the usual one, and at least this much over it
    public float stutterRatio = 1.5f;
    public float stutterMinMs = 4;
    public float systemWarningMs = .5f;
    public float systemBadMs = 2;

    // keys. Each input (the keyboard, the pad) has the panel's button and, if the project adds one, the parts' button.
    // With both, the first shows and hides the panel and the second shows the parts while it shows; with the panel's
    // alone, it cycles hidden → panel → panel with its parts → hidden. None (or an empty chord) is no parts button.
    public KeyCode panelKey = KeyCode.F3;
    public KeyCode detailsKey = KeyCode.F4;

    // pad chords: every button held, one of them just pressed, on any pad
    public enum InputSource { InputSystem, InputManager }
    [Tooltip( "Which input the panel reads when the project has both on (Active Input Handling: Both)" )]
    public InputSource inputSource = InputSource.InputSystem;
    // Input System: GamepadButton names, the same on every platform; empty for none
    public string[] panelPad = { "LeftStick", "RightStick" };
    public string[] detailsPad = { };
    // old input manager: joystick buttons, whose numbers change with the platform (these are Windows' XInput:
    // 6 View, 8 L3, 9 R3); None for none
    public KeyCode[] panelJoystick = { KeyCode.JoystickButton8, KeyCode.JoystickButton9 };
    public KeyCode[] detailsJoystick = { };

    /// <summary>The keyboard has a parts key: its panel key shows and hides instead of cycling.</summary>
    public bool KeysHaveParts => detailsKey != KeyCode.None;
    /// <summary>The pad, on the input that is read, has a parts chord: its panel chord shows and hides instead of cycling.</summary>
    public bool PadHasParts => ReadsInputSystem ? Bound( detailsPad ) : Bound( detailsJoystick );

    public static bool Bound( string[] chord ) => chord != null && Array.Exists( chord, b => !string.IsNullOrEmpty( b ) );
    public static bool Bound( KeyCode[] chord ) => chord != null && Array.Exists( chord, c => c != KeyCode.None );

    /// <summary>Input System's GamepadButton names, and their Xbox names, short to fit the panel's hints.</summary>
    public static readonly string[] PAD_BUTTONS =
    {
        "", "South", "East", "West", "North", "DpadUp", "DpadDown", "DpadLeft", "DpadRight",
        "LeftShoulder", "RightShoulder", "LeftTrigger", "RightTrigger", "LeftStick", "RightStick", "Start", "Select",
    };
    public static readonly string[] PAD_LABELS =
    {
        "—", "A", "B", "X", "Y", "D-pad up", "D-pad down", "D-pad left", "D-pad right",
        "LB", "RB", "LT", "RT", "L3", "R3", "Menu", "View",
    };
    /// <summary>The old input manager's first joystick buttons, as Windows (XInput) numbers them.</summary>
    public static readonly string[] XINPUT = { "A", "B", "X", "Y", "LB", "RB", "View", "Menu", "L3", "R3" };

    /// <summary>The panel's chord as players read it (L3+R3), from the input it reads.</summary>
    public string PanelChordName => ChordName( panelPad, panelJoystick );
    /// <summary>The details' chord as players read it.</summary>
    public string DetailsChordName => ChordName( detailsPad, detailsJoystick );

    string ChordName( string[] pad, KeyCode[] joystick )
    {
        var names = new System.Collections.Generic.List<string>();
        if( ReadsInputSystem )
        {
            foreach( var button in pad )
            {
                var at = Array.IndexOf( PAD_BUTTONS, button );
                if( at > 0 ) names.Add( PAD_LABELS[at] );
            }
        }
        else
        {
            foreach( var code in joystick )
            {
                var number = code - KeyCode.JoystickButton0;
                if( number >= 0 && number < 20 ) names.Add( number < XINPUT.Length ? XINPUT[number] : $"B{number}" );
            }
        }
        return names.Count > 0 ? string.Join( "+", names ) : "–";
    }

    /// <summary>The Input System package is in the project and Active Input Handling reads it.</summary>
    public static bool InputSystemOn =>
#if HEALTH_METRICS_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
        true;
#else
        false;
#endif

    /// <summary>Active Input Handling reads the old input manager.</summary>
    public static bool InputManagerOn =>
#if ENABLE_LEGACY_INPUT_MANAGER
        true;
#else
        false;
#endif

    /// <summary>The Input System is read: alone, or chosen when both are on.</summary>
    public bool ReadsInputSystem => InputSystemOn && ( !InputManagerOn || inputSource == InputSource.InputSystem );
    /// <summary>The old input manager is read: alone, or chosen when both are on.</summary>
    public bool ReadsInputManager => InputManagerOn && !ReadsInputSystem;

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
