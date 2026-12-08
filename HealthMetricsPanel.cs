#if HEALTH_METRICS
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Profiling;
#if HEALTH_METRICS_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using Mode = HealthMetricsPanelView.Mode;

/// <summary>
/// Health metrics' on-screen panel (HealthMetrics installs it). The panel key (F3) cycles hidden, see-through (to keep playing with the
/// game visible behind it) and solid; the details key (F4) adds the probes' parts. The probes show heaviest first.
/// It samples every frame for the report even while hidden. HealthMetricsPanelView draws it.
/// </summary>
public class HealthMetricsPanel : MonoBehaviour
{
    const int MAX_ROWS = 16;
    const int IDLE_FRAMES = 120;

    Mode mode;
    bool details;
    bool visible => mode != Mode.Hidden;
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
        if( Pressed( settings.panelKey ) ) mode = (Mode)( ( (int)mode + 1 ) % 3 );
        if( Pressed( settings.detailsKey ) ) details = !details;
        if( !visible ) return;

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
        if( !visible || Event.current.type != EventType.Repaint ) return;
        data.label = HealthMetrics.Label;
        data.hitches = HealthMetrics.Hitches;
        data.worstMs = HealthMetrics.WorstMs;
        data.history = HealthMetrics.FrameHistory;
        data.cursor = HealthMetrics.FrameCursor;
        data.timingAvailable = HealthMetrics.FrameTimingAvailable;
        data.cpuMain = HealthMetrics.CpuMain.SmoothMs; data.cpuMainPeak = HealthMetrics.CpuMain.PeakMs;
        data.cpuRender = HealthMetrics.CpuRender.SmoothMs; data.cpuRenderPeak = HealthMetrics.CpuRender.PeakMs;
        data.gpu = HealthMetrics.Gpu.SmoothMs; data.gpuPeak = HealthMetrics.Gpu.PeakMs;

        GatherRows();
        var frame = Time.frameCount;
        data.rows.Clear();
        foreach( var probe in rows )
            data.rows.Add( new HealthMetricsSnapshot.Row { name = probe.Name, part = probe.Parent != null, idle = frame - probe.Frame > IDLE_FRAMES,
                ms = probe.SmoothMs, peak = probe.PeakMs, calls = probe.LastCalls } );
        var settings = HealthMetricsSettings.Current;
        view.Draw( data, settings, mode, details, Mathf.Clamp( Screen.height / 1080f, .7f, 2f ) * settings.scale );
    }

    // from the Input System when the project has it, else the old input manager
    static bool Pressed( KeyCode code )
    {
#if HEALTH_METRICS_INPUT_SYSTEM
        var keyboard = Keyboard.current;
        return keyboard != null && System.Enum.TryParse( InputSystemName( code ), out Key key ) && key != Key.None && keyboard[key].wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetKeyDown( code );
#else
        return false;
#endif
    }

#if HEALTH_METRICS_INPUT_SYSTEM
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

    void GatherRows()
    {
        rows.Clear();
        var probes = HealthMetrics.Probes;
        lock( probes )
        {
            foreach( var probe in probes )
                if( probe.Parent == null && probe.Frame >= 0 ) rows.Add( probe );
            rows.Sort( ( a, b ) => b.SmoothMs.CompareTo( a.SmoothMs ) );
            if( rows.Count > MAX_ROWS ) rows.RemoveRange( MAX_ROWS, rows.Count - MAX_ROWS );
            if( !details ) return;
            // each part right under its probe, heaviest first
            for( int i = rows.Count - 1; i >= 0; i-- )
            {
                var parent = rows[i];
                var at = i + 1;
                var parts = new List<HealthMetrics.Probe>();
                foreach( var probe in probes ) if( probe.Parent == parent && probe.Frame >= 0 ) parts.Add( probe );
                parts.Sort( ( a, b ) => b.SmoothMs.CompareTo( a.SmoothMs ) );
                rows.InsertRange( at, parts );
            }
        }
    }
}
#endif
