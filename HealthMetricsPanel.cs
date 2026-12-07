#if HEALTH_METRICS
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Profiling;
#if HEALTH_METRICS_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif
using Mode = HealthMetricsPanelView.Mode;

/// <summary>
/// Health metrics' on-screen panel (HealthMetrics installs it). F3 cycles hidden, see-through (to keep playing with the
/// game visible behind it) and solid; F4 adds the probes' parts. The probes show heaviest first.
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
        if( Pressed( 3 ) ) mode = (Mode)( ( (int)mode + 1 ) % 3 );
        if( Pressed( 4 ) ) details = !details;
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

        GatherRows();
        var frame = Time.frameCount;
        data.rows.Clear();
        foreach( var probe in rows )
            data.rows.Add( new HealthMetricsSnapshot.Row { name = probe.Name, part = probe.Parent != null, idle = frame - probe.Frame > IDLE_FRAMES,
                ms = probe.SmoothMs, peak = probe.PeakMs, calls = probe.LastCalls } );
        view.Draw( data, mode, details, Screen.height );
    }

    // F3 or F4, from the Input System when the project has it, else the old input manager
    static bool Pressed( int f )
    {
#if HEALTH_METRICS_INPUT_SYSTEM
        var keyboard = Keyboard.current;
        return keyboard != null && ( f == 3 ? keyboard.f3Key : keyboard.f4Key ).wasPressedThisFrame;
#elif ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetKeyDown( f == 3 ? KeyCode.F3 : KeyCode.F4 );
#else
        return false;
#endif
    }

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
