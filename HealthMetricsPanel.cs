#if HEALTH_METRICS
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Profiling;
#if HEALTH_METRICS_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Health metrics' on-screen panel (HealthMetrics installs it). The panel key (F3) shows and hides it, as see-through as
/// the project's settings make it (one opacity for the game: a racer keeps the track visible, a first-person game may
/// want it solid); the details key (F4) adds the probes' parts while it shows. The pad's chord (L3 + R3) has no
/// parts chord by default, so it cycles hidden → panel → panel with its parts → hidden; each input can have either; the hints name the keys or the chords, whichever was used last. Read from the
/// input the project uses (HealthMetricsSettings). The probes show heaviest first,
/// the ones that stopped running dimmed at the end.
/// It samples every frame for the report even while hidden. HealthMetricsPanelView draws it.
/// </summary>
public class HealthMetricsPanel : MonoBehaviour
{
    const int MAX_ROWS = 16;
    const int IDLE_FRAMES = 120;

    bool visible;
    bool details;
    bool warmed;
    readonly HealthMetricsPanelView view = new();
    readonly HealthMetricsSnapshot data = new();
    readonly List<HealthMetrics.Probe> rows = new();
    float statsClock;
    int statFrames;
    float statMs, statPeak;

    void FixedUpdate() => HealthMetrics.CountFixedStep();

    void Update()
    {
        var settings = HealthMetricsSettings.Current;
        // each input on its own: with a parts button its panel button shows and hides, without one it cycles
        if( Pressed( settings, settings.panelKey ) ) PanelButton( settings.KeysHaveParts );
        if( Chord( settings, settings.panelPad, settings.panelJoystick ) ) PanelButton( settings.PadHasParts );
        if( !visible ) return;
        // the parts only while the panel shows: their button can then be one that the game also uses
        if( ( settings.KeysHaveParts && Pressed( settings, settings.detailsKey ) ) ||
            ( settings.PadHasParts && Chord( settings, settings.detailsPad, settings.detailsJoystick ) ) ) details = !details;
        TrackDevice( settings );

        // the numbers on top change twice a second, readable rather than flickering
        var ms = Time.unscaledDeltaTime * 1000f;
        statFrames++;
        statMs += ms;
        statPeak = Mathf.Max( statPeak, ms );
        statsClock += Time.unscaledDeltaTime;
        if( statsClock < .5f ) return;
        data.avgMs = statMs / statFrames;
        data.fps = 1000f / Mathf.Max( .001f, data.avgMs );
        data.peakMs = statPeak;
        statsClock = statMs = statPeak = 0;
        statFrames = 0;
        data.mono = Profiler.GetMonoUsedSizeLong();
        data.used = Profiler.GetTotalAllocatedMemoryLong();
        data.reserved = Profiler.GetTotalReservedMemoryLong();
    }

    void OnGUI()
    {
        if( Event.current.type != EventType.Repaint ) return;
        if( visible ) Draw();
        else if( !warmed ) Warm();
        warmed = true;
    }

    // the first drawing costs 0.15 to 0.4 s while Unity prepares what IMGUI draws with: drawn once, fully
    // transparent, in the game's first frame, it is spent while the game starts instead of when the panel first opens
    void Warm()
    {
        var color = GUI.color;
        GUI.color = Color.clear;
        Draw();
        view.WarmText();
        GUI.color = color;
    }

    void Draw()
    {
        data.label = HealthMetrics.Label;
        data.hitches = HealthMetrics.Hitches;
        data.worstMs = HealthMetrics.WorstMs;
        data.history = HealthMetrics.FrameHistory;
        data.cursor = HealthMetrics.FrameCursor;
        data.timingAvailable = HealthMetrics.FrameTimingAvailable;
        data.cpuMain = HealthMetrics.CpuMain.RecentMs; data.cpuMainPeak = HealthMetrics.CpuMain.PeakMs;
        data.cpuRender = HealthMetrics.CpuRender.RecentMs; data.cpuRenderPeak = HealthMetrics.CpuRender.PeakMs;
        data.gpu = HealthMetrics.Gpu.RecentMs; data.gpuPeak = HealthMetrics.Gpu.PeakMs;

        GatherRows();
        var frame = Time.frameCount;
        data.rows.Clear();
        foreach( var probe in rows )
            data.rows.Add( new HealthMetricsSnapshot.Row { name = probe.Name, part = probe.Parent != null, idle = Idle( probe ),
                ms = probe.AverageMs, peak = probe.PeakMs, calls = probe.LastCalls } );
        var settings = HealthMetricsSettings.Current;
        view.padHints = usingPad;
        view.Draw( data, settings, details, Mathf.Clamp( Screen.height / 1080f, .7f, 2f ) * settings.scale );
    }

    // from the input the project reads (HealthMetricsSettings.ReadsInputSystem)
    static bool Pressed( HealthMetricsSettings settings, KeyCode code )
    {
#if HEALTH_METRICS_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
        if( settings.ReadsInputSystem )
        {
            var keyboard = Keyboard.current;
            return keyboard != null && System.Enum.TryParse( InputSystemName( code ), out Key key ) && key != Key.None && keyboard[key].wasPressedThisFrame;
        }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        if( settings.ReadsInputManager ) return Input.GetKeyDown( code );
#endif
        return false;
    }

    void PanelButton( bool hasParts )
    {
        if( hasParts ) visible = !visible;
        // hidden → panel → panel with its parts → hidden
        else if( !visible ) { visible = true; details = false; }
        else if( !details ) details = true;
        else { visible = false; details = false; }
    }

    // the hints follow the last thing pressed: a key (or the mouse) or a pad button
    bool usingPad;
#if HEALTH_METRICS_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
    static UnityEngine.InputSystem.LowLevel.GamepadButton[] padButtons;
#endif

    void TrackDevice( HealthMetricsSettings settings )
    {
#if HEALTH_METRICS_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
        if( settings.ReadsInputSystem )
        {
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            if( ( keyboard != null && keyboard.anyKey.wasPressedThisFrame ) || ( mouse != null && mouse.leftButton.wasPressedThisFrame ) ) usingPad = false;
            if( padButtons == null )
            {
                var buttons = new List<UnityEngine.InputSystem.LowLevel.GamepadButton>();
                foreach( var name in HealthMetricsSettings.PAD_BUTTONS )
                    if( System.Enum.TryParse( name, out UnityEngine.InputSystem.LowLevel.GamepadButton button ) ) buttons.Add( button );
                padButtons = buttons.ToArray();
            }
            foreach( var gamepad in Gamepad.all )
                foreach( var button in padButtons )
                    if( gamepad[button].wasPressedThisFrame ) { usingPad = true; return; }
            return;
        }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        if( settings.ReadsInputManager && Input.anyKeyDown )
        {
            usingPad = false;
            for( var code = KeyCode.JoystickButton0; code <= KeyCode.JoystickButton19; code++ )
                if( Input.GetKeyDown( code ) ) { usingPad = true; return; }
        }
#endif
    }

    // every button of the chord held and one of them pressed this frame, so it fires once; empty slots are skipped
    static bool Chord( HealthMetricsSettings settings, string[] pad, KeyCode[] joystick )
    {
#if HEALTH_METRICS_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
        if( settings.ReadsInputSystem )
        {
            foreach( var gamepad in Gamepad.all )
            {
                bool held = true, pressed = false, any = false;
                foreach( var name in pad )
                {
                    if( string.IsNullOrEmpty( name ) || !System.Enum.TryParse( name, out UnityEngine.InputSystem.LowLevel.GamepadButton button ) ) continue;
                    var control = gamepad[button];
                    any = true;
                    held &= control.isPressed;
                    pressed |= control.wasPressedThisFrame;
                }
                if( any && held && pressed ) return true;
            }
            return false;
        }
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
        if( settings.ReadsInputManager )
        {
            bool held = true, pressed = false, any = false;
            foreach( var code in joystick )
            {
                if( code == KeyCode.None ) continue;
                any = true;
                held &= Input.GetKey( code );
                pressed |= Input.GetKeyDown( code );
            }
            return any && held && pressed;
        }
#endif
        return false;
    }

#if HEALTH_METRICS_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
    // the two enums name a few keys differently
    static string InputSystemName( KeyCode code ) => code switch
    {
        KeyCode.BackQuote => "Backquote",
        KeyCode.Return => "Enter",
        KeyCode.LeftControl => "LeftCtrl",
        KeyCode.RightControl => "RightCtrl",
        _ => code.ToString().Replace( "Alpha", "Digit" ).Replace( "Keypad", "Numpad" ),
    };
#endif

    // not run for a while: its numbers are from when it last did
    static bool Idle( HealthMetrics.Probe probe ) => Time.frameCount - probe.Frame > IDLE_FRAMES;

    // the ones running now first, then the ones that stopped, so an old cost never tops the list
    static int Heaviest( HealthMetrics.Probe a, HealthMetrics.Probe b )
    {
        var idle = Idle( a ).CompareTo( Idle( b ) );
        return idle != 0 ? idle : b.AverageMs.CompareTo( a.AverageMs );
    }

    void GatherRows()
    {
        rows.Clear();
        var probes = HealthMetrics.Probes;
        lock( probes )
        {
            foreach( var probe in probes )
                if( probe.Parent == null && probe.Frame >= 0 ) rows.Add( probe );
            rows.Sort( Heaviest );
            if( rows.Count > MAX_ROWS ) rows.RemoveRange( MAX_ROWS, rows.Count - MAX_ROWS );
            if( !details ) return;
            // each part right under its probe, heaviest first
            for( int i = rows.Count - 1; i >= 0; i-- )
            {
                var parent = rows[i];
                var at = i + 1;
                var parts = new List<HealthMetrics.Probe>();
                foreach( var probe in probes ) if( probe.Parent == parent && probe.Frame >= 0 ) parts.Add( probe );
                parts.Sort( Heaviest );
                rows.InsertRange( at, parts );
            }
        }
    }
}
#endif
