#if HEALTH_METRICS
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.Rendering;

/// <summary>
/// The stutter log. A stutter is a frame much longer than the ones around it (HealthMetricsSettings.stutterRatio and
/// stutterMinMs over the usual frame), so it finds the 20 ms frame in a 10 ms race, which a fixed limit misses.
/// Every stutter is a row of stutters_*.csv beside Player.log, written while playing (a crash keeps them). At quit the
/// report gets a summary: whose time it was, how regular they are, and which probes and counters ran in the stutters
/// more often than in the other frames.
/// Each frame is also split by the phases of Unity's player loop, which shows time no probe measures.
/// Frames of a renderer put to sleep (OnDemandRendering) and the first ones of a scene are not judged.
/// </summary>
internal static class HealthMetricsStutters
{
    // frames kept: a frame is judged once its GPU time had time to arrive
    const int KEPT = 32;
    const int JUDGE_AFTER = 12;
    // the GPU's queue makes the main thread wait for an older frame: the stutter can come this many frames after its cause
    const int LAGS = 3;
    const int SETTLE_FRAMES = 60;
    const int MAX_ROWS = 20000;
    const float FLUSH_SECONDS = 5;
    const float CONTEXT_SECONDS = .5f;
    // stutters further apart than this are not part of one rhythm
    const float MAX_GAP_MS = 2000;

    enum Phase { Wait, Initialization, EarlyUpdate, FixedUpdate, PreUpdate, Update, PreLateUpdate, PostLateUpdate, Between }
    const int PHASES = 9;
    enum Cause { MainThread, GarbageCollection, Gpu, RenderThread, Presentation, Unexplained }
    static readonly string[] CAUSES = { "main thread", "main thread, with a garbage collection", "GPU", "render thread",
        "waiting for the last frame to be presented (GPU work its reading missed, the driver, the display or another program)", "not explained by any reading" };
    static readonly string[] CAUSE_KEYS = { "main", "main+gc", "gpu", "render", "present", "unexplained" };

    sealed class Frame
    {
        public int number = -1, steps, collections, logs;
        public bool asleep, skipped;
        public float time, ms;
        public long heapDelta, earliestTick, latestTick, draws, passes, triangles;
        public string scene, context;
        public double main, presentWait, render, gpu;
        public readonly double[] phases = new double[PHASES];
        public float[] probes = new float[64];
        public float[] counters = new float[16];
    }

    /// <summary>The usual value: moves a little toward each sample, so a few long frames do not move it (a running median).</summary>
    struct Usual
    {
        internal double Value;
        internal void Add( double sample )
        {
            if( sample <= 0 ) return;
            if( Value <= 0 ) { Value = sample; return; }
            var step = Value * .03;
            Value += Math.Clamp( sample - Value, -step, step );
        }
    }

    /// <summary>How often something ran, and how much, in all judged frames and in the stutters.</summary>
    sealed class Presence
    {
        public int ran;
        public double sum, stutterSum;
        public readonly int[] stutterRan = new int[LAGS];
    }

    sealed class Place { public int frames, stutters; public double worst; }

    static readonly Frame[] ring = new Frame[KEPT];
    static readonly double[] phaseMs = new double[PHASES];
    static readonly List<Presence> probePresence = new(), counterPresence = new();
    static readonly Dictionary<(string scene, string context), Place> places = new();
    static readonly List<(int frames, float ms)> gaps = new();
    static readonly int[] byCause = new int[6];
    static readonly double[] phaseExtra = new double[PHASES];
    static readonly Usual[] usualPhase = new Usual[PHASES];
    static Usual usualMs, usualMain, usualRender, usualGpu, usualPresent;
    static readonly StringBuilder rows = new();
    static readonly object fileLock = new();
    static System.Threading.Tasks.Task writing;
    static ProfilerRecorder draws, passes, triangles;
    static Phase phase;
    static long phaseSince;
    static int settle, judged, stutters, lastStutter, written, logs;
    static float lastStutterTime, nextFlush, nextContext;
    static double stutterExtra;
    static string settledScene, context, path;

    internal static Func<string> ContextSource;

    internal static void Reset()
    {
        for( int i = 0; i < KEPT; i++ ) ring[i] = new Frame();
        Array.Clear( phaseMs, 0, PHASES );
        Array.Clear( phaseExtra, 0, PHASES );
        Array.Clear( usualPhase, 0, PHASES );
        Array.Clear( byCause, 0, byCause.Length );
        probePresence.Clear();
        counterPresence.Clear();
        places.Clear();
        gaps.Clear();
        rows.Clear();
        usualMs = usualMain = usualRender = usualGpu = usualPresent = default;
        phase = Phase.Between;
        phaseSince = 0;
        settle = SETTLE_FRAMES;
        judged = stutters = written = logs = 0;
        lastStutter = -1;
        nextFlush = nextContext = 0;
        stutterExtra = 0;
        settledScene = context = path = null;
        ContextSource = null;
        Release();
    }

    static void Release()
    {
        Application.logMessageReceivedThreaded -= CountLog;
        if( draws.Valid ) draws.Dispose();
        if( passes.Valid ) passes.Dispose();
        if( triangles.Valid ) triangles.Dispose();
    }

    internal static void Install( string folder )
    {
        path = Path.Combine( folder, $"stutters_{DateTime.Now:yyMMdd-HHmmss}.csv" );
        Application.logMessageReceivedThreaded += CountLog;
        // counters a release player keeps; one that is not there leaves its column empty
        draws = ProfilerRecorder.StartNew( ProfilerCategory.Render, "Draw Calls Count" );
        passes = ProfilerRecorder.StartNew( ProfilerCategory.Render, "SetPass Calls Count" );
        triangles = ProfilerRecorder.StartNew( ProfilerCategory.Render, "Triangles Count" );
    }

    static void CountLog( string message, string stack, LogType type ) => System.Threading.Interlocked.Increment( ref logs );

    // ---- the phases of the player loop

    /// <summary>Puts a clock at the start of each phase of the loop (EarlyUpdate's is the metrics' own sampling).</summary>
    internal static void AddClocks( ref PlayerLoopSystem loop )
    {
        for( int i = 0; i < loop.subSystemList.Length; i++ )
        {
            ref var system = ref loop.subSystemList[i];
            var type = system.type;
            if( type == typeof( UnityEngine.PlayerLoop.TimeUpdate ) ) Clock( ref system, Phase.Wait );
            else if( type == typeof( UnityEngine.PlayerLoop.Initialization ) ) Clock( ref system, Phase.Initialization );
            else if( type == typeof( UnityEngine.PlayerLoop.FixedUpdate ) ) Clock( ref system, Phase.FixedUpdate );
            else if( type == typeof( UnityEngine.PlayerLoop.PreUpdate ) ) Clock( ref system, Phase.PreUpdate );
            else if( type == typeof( UnityEngine.PlayerLoop.Update ) ) Clock( ref system, Phase.Update );
            else if( type == typeof( UnityEngine.PlayerLoop.PreLateUpdate ) ) Clock( ref system, Phase.PreLateUpdate );
            else if( type == typeof( UnityEngine.PlayerLoop.PostLateUpdate ) ) Clock( ref system, Phase.PostLateUpdate, true );
        }
    }

    static void Clock( ref PlayerLoopSystem system, Phase starts, bool last = false )
    {
        var list = new List<PlayerLoopSystem>( system.subSystemList ?? Array.Empty<PlayerLoopSystem>() );
        list.RemoveAll( s => s.type == typeof( HealthMetricsStutters ) );
        list.Insert( 0, new PlayerLoopSystem { type = typeof( HealthMetricsStutters ), updateDelegate = () => Enter( starts ) } );
        if( last ) list.Add( new PlayerLoopSystem { type = typeof( HealthMetricsStutters ), updateDelegate = () => Enter( Phase.Between ) } );
        system.subSystemList = list.ToArray();
    }

    static void Enter( Phase next )
    {
        var now = Stopwatch.GetTimestamp();
        if( phaseSince != 0 ) phaseMs[(int)phase] += ( now - phaseSince ) * 1000.0 / Stopwatch.Frequency;
        phase = next;
        phaseSince = now;
    }

    /// <summary>The sampling at the start of EarlyUpdate: what the clocks added since the last one is the frame's.</summary>
    internal static void EnterEarlyUpdate() => Enter( Phase.EarlyUpdate );

    /// <summary>The frame's phases were read, or it was not recorded: the next one starts from zero.</summary>
    internal static void ClearPhases()
    {
        Array.Clear( phaseMs, 0, PHASES );
        System.Threading.Interlocked.Exchange( ref logs, 0 );
        foreach( var counter in HealthMetrics.Counters ) counter.Clear();
    }

    // ---- the frames

    internal static void Record( int number, string scene, float time, float ms, int steps, int collections, long heapDelta, long earliestTick, long latestTick )
    {
        if( scene != settledScene ) { settledScene = scene; settle = SETTLE_FRAMES; nextContext = 0; }
        if( time >= nextContext )
        {
            nextContext = time + CONTEXT_SECONDS;
            try { context = ContextSource?.Invoke() ?? ""; }
            catch( Exception ) { context = ""; }
        }
        // asleep, frames are long on purpose; waking takes a few to settle
        var asleep = OnDemandRendering.renderFrameInterval > 1;
        if( asleep ) settle = Mathf.Max( settle, 10 );

        var frame = ring[number % KEPT];
        frame.number = number;
        frame.asleep = asleep;
        frame.skipped = asleep || settle > 0;
        if( settle > 0 ) settle--;
        frame.scene = scene;
        frame.context = context;
        frame.time = time;
        frame.ms = ms;
        frame.steps = steps;
        frame.collections = collections;
        frame.heapDelta = heapDelta;
        frame.earliestTick = earliestTick;
        frame.latestTick = latestTick;
        frame.main = frame.presentWait = frame.render = frame.gpu = 0;
        frame.draws = Last( draws );
        frame.passes = Last( passes );
        frame.triangles = Last( triangles );
        frame.logs = logs;
        Array.Copy( phaseMs, frame.phases, PHASES );

        var probes = HealthMetrics.Probes;
        lock( probes )
        {
            if( frame.probes.Length < probes.Count ) frame.probes = new float[probes.Count * 2];
            Array.Clear( frame.probes, 0, frame.probes.Length );
            foreach( var probe in probes ) frame.probes[probe.Index] = (float)probe.MsInFrame( number );
        }
        var counters = HealthMetrics.Counters;
        if( frame.counters.Length < counters.Count ) frame.counters = new float[counters.Count * 2];
        Array.Clear( frame.counters, 0, frame.counters.Length );
        for( int i = 0; i < counters.Count; i++ ) frame.counters[i] = (float)counters[i].InFrame;

        Judge( Kept( number - JUDGE_AFTER ) );
        if( time < nextFlush ) return;
        nextFlush = time + FLUSH_SECONDS;
        Flush( false );
    }

    static long Last( ProfilerRecorder recorder ) => recorder.Valid && recorder.Count > 0 ? recorder.LastValue : -1;

    static Frame Kept( int number )
    {
        if( number < 0 ) return null;
        var frame = ring[number % KEPT];
        return frame.number == number ? frame : null;
    }

    /// <summary>A reading of FrameTimingManager, which arrives some frames late, goes to the frame it started in.</summary>
    internal static void Match( in FrameTiming timing )
    {
        var start = (long)timing.frameStartTimestamp;
        foreach( var frame in ring )
        {
            if( frame.number < 0 || start <= frame.earliestTick || start > frame.latestTick ) continue;
            if( timing.cpuMainThreadFrameTime > 0 )
            {
                frame.main = timing.cpuMainThreadFrameTime;
                frame.presentWait = timing.cpuMainThreadPresentWaitTime;
            }
            if( timing.cpuRenderThreadFrameTime > 0 ) frame.render = timing.cpuRenderThreadFrameTime;
            if( timing.gpuFrameTime > 0 ) frame.gpu = timing.gpuFrameTime;
            return;
        }
    }

    static void Judge( Frame frame )
    {
        if( frame == null ) return;
        var usual = usualMs.Value;
        if( !frame.asleep ) usualMs.Add( frame.ms );
        if( frame.skipped || usual <= 0 ) return;

        judged++;
        var settings = HealthMetricsSettings.Current;
        var stutter = frame.ms > Math.Max( usual * settings.stutterRatio, usual + settings.stutterMinMs );
        if( !places.TryGetValue( (frame.scene, frame.context), out var place ) ) places.Add( (frame.scene, frame.context), place = new Place() );
        place.frames++;
        Count( probePresence, frame, HealthMetrics.Probes.Count, stutter, false );
        Count( counterPresence, frame, HealthMetrics.Counters.Count, stutter, true );
        if( !stutter )
        {
            usualMain.Add( frame.main );
            usualRender.Add( frame.render );
            usualGpu.Add( frame.gpu );
            usualPresent.Add( frame.presentWait );
            for( int i = 0; i < PHASES; i++ ) usualPhase[i].Add( frame.phases[i] );
            return;
        }

        stutters++;
        place.stutters++;
        place.worst = Math.Max( place.worst, frame.ms );
        stutterExtra += frame.ms - usual;
        for( int i = 0; i < PHASES; i++ ) phaseExtra[i] += frame.phases[i] - usualPhase[i].Value;
        var gapFrames = lastStutter < 0 ? 0 : frame.number - lastStutter;
        var gapMs = lastStutter < 0 ? 0 : ( frame.time - lastStutterTime ) * 1000;
        if( gapFrames > 0 && gapMs < MAX_GAP_MS && gaps.Count < MAX_ROWS ) gaps.Add( (gapFrames, gapMs) );
        lastStutter = frame.number;
        lastStutterTime = frame.time;
        var cause = Explain( frame, usual );
        byCause[(int)cause]++;
        if( written < MAX_ROWS ) Row( frame, usual, cause, gapFrames, gapMs );
    }

    // whose time went over its usual by at least half of what the frame did. The main thread first: a frame it holds
    // also stretches the GPU's. A GPU stall reaches the main thread a frame or two later, so the ones before count too.
    static Cause Explain( Frame frame, double usual )
    {
        var half = ( frame.ms - usual ) * .5;
        if( frame.main > 0 ? frame.main - usualMain.Value > half : Work( frame ) - UsualWork() > half )
            return frame.collections > 0 ? Cause.GarbageCollection : Cause.MainThread;
        var gpu = 0.0;
        for( int lag = 0; lag < LAGS; lag++ ) gpu = Math.Max( gpu, Kept( frame.number - lag )?.gpu ?? 0 );
        if( gpu > 0 && usualGpu.Value > 0 && gpu - usualGpu.Value > half ) return Cause.Gpu;
        if( frame.render > 0 && frame.render - usualRender.Value > half ) return Cause.RenderThread;
        // Unity's GPU time misses some of the work (in a test, most bursts of blits read as nothing), but the main thread
        // waits for it all the same
        var waited = Math.Max( frame.presentWait - usualPresent.Value, frame.phases[(int)Phase.Wait] - usualPhase[(int)Phase.Wait].Value );
        return waited > half ? Cause.Presentation : Cause.Unexplained;
    }

    // the loop's own time without the waits, where FrameTimingManager has no reading
    static double Work( Frame frame )
    {
        var sum = 0.0;
        for( int i = (int)Phase.Initialization; i <= (int)Phase.PreLateUpdate; i++ ) sum += frame.phases[i];
        return sum;
    }

    static double UsualWork()
    {
        var sum = 0.0;
        for( int i = (int)Phase.Initialization; i <= (int)Phase.PreLateUpdate; i++ ) sum += usualPhase[i].Value;
        return sum;
    }

    static float ValueOf( Frame frame, int index, bool counters )
    {
        var values = counters ? frame.counters : frame.probes;
        return index < values.Length ? values[index] : 0;
    }

    static void Count( List<Presence> all, Frame frame, int count, bool stutter, bool counters )
    {
        while( all.Count < count ) all.Add( new Presence() );
        for( int i = 0; i < count; i++ )
        {
            var value = ValueOf( frame, i, counters );
            if( value > 0 ) all[i].ran++;
            all[i].sum += value;
            if( !stutter ) continue;
            all[i].stutterSum += value;
            for( int lag = 0; lag < LAGS; lag++ )
            {
                var before = Kept( frame.number - lag );
                if( before != null && ValueOf( before, i, counters ) > 0 ) all[i].stutterRan[lag]++;
            }
        }
    }

    // ---- the file

    static string N( double value ) => value.ToString( "0.###", CultureInfo.InvariantCulture );
    static string Reading( double value ) => value > 0 ? N( value ) : "";
    static string Text( string value ) => string.IsNullOrEmpty( value ) ? "" : "\"" + value.Replace( "\"", "\"\"" ) + "\"";

    static void Row( Frame frame, double usual, Cause cause, int gapFrames, float gapMs )
    {
        if( written++ == 0 )
        {
            rows.Append( "frame,seconds,scene,context,cause,ms,usualMs,framesSinceLast,msSinceLast,cpuMain,presentWait,cpuRender,gpu,gpu1Before,gpu2Before,usualMain,usualPresentWait,usualRender,usualGpu" );
            for( int i = 0; i < PHASES; i++ ) rows.Append( ",loop" ).Append( (Phase)i );
            rows.Append( ",fixedSteps,gen0GC,heapDeltaBytes,logs,drawCalls,setPasses,triangles,focused,counters,probes,probes1Before,probes2Before\n" );
        }
        rows.Append( frame.number ).Append( ',' ).Append( N( frame.time ) ).Append( ',' ).Append( Text( frame.scene ) ).Append( ',' ).Append( Text( frame.context ) )
            .Append( ',' ).Append( CAUSE_KEYS[(int)cause] ).Append( ',' ).Append( N( frame.ms ) ).Append( ',' ).Append( N( usual ) )
            .Append( ',' ).Append( gapFrames ).Append( ',' ).Append( N( gapMs ) )
            .Append( ',' ).Append( Reading( frame.main ) ).Append( ',' ).Append( frame.main > 0 ? N( frame.presentWait ) : "" ).Append( ',' ).Append( Reading( frame.render ) );
        for( int lag = 0; lag < LAGS; lag++ ) rows.Append( ',' ).Append( Reading( Kept( frame.number - lag )?.gpu ?? 0 ) );
        rows.Append( ',' ).Append( Reading( usualMain.Value ) ).Append( ',' ).Append( Reading( usualPresent.Value ) ).Append( ',' ).Append( Reading( usualRender.Value ) ).Append( ',' ).Append( Reading( usualGpu.Value ) );
        for( int i = 0; i < PHASES; i++ ) rows.Append( ',' ).Append( N( frame.phases[i] ) );
        rows.Append( ',' ).Append( frame.steps ).Append( ',' ).Append( frame.collections ).Append( ',' ).Append( frame.heapDelta ).Append( ',' ).Append( frame.logs );
        Whole( frame.draws );
        Whole( frame.passes );
        Whole( frame.triangles );
        rows.Append( ',' ).Append( Application.isFocused ? 1 : 0 ).Append( ',' );
        var counters = HealthMetrics.Counters;
        for( int i = 0; i < counters.Count; i++ )
            if( ValueOf( frame, i, true ) > 0 ) rows.Append( counters[i].Name ).Append( '=' ).Append( N( ValueOf( frame, i, true ) ) ).Append( ' ' );
        for( int lag = 0; lag < LAGS; lag++ )
        {
            rows.Append( ',' );
            var before = Kept( frame.number - lag );
            if( before == null ) continue;
            foreach( var probe in HealthMetrics.Probes )
            {
                var ms = ValueOf( before, probe.Index, false );
                // what costs next to nothing is only noise here; the summary counts it all the same
                if( ms >= .02f ) rows.Append( probe.Name ).Append( '=' ).Append( N( ms ) ).Append( ' ' );
            }
        }
        rows.Append( '\n' );

        static void Whole( long value )
        {
            rows.Append( ',' );
            if( value >= 0 ) rows.Append( value );
        }
    }

    // on a worker, so the log does not make the stutters it looks for
    static void Flush( bool now )
    {
        // at quit, what a worker is still writing goes first
        if( now ) writing?.Wait( 1000 );
        if( rows.Length == 0 || path == null ) return;
        var text = rows.ToString();
        rows.Clear();
        var file = path;
#if UNITY_WEBGL && !UNITY_EDITOR
        now = true;
#endif
        if( now ) Write();
        else writing = System.Threading.Tasks.Task.Run( Write );

        void Write()
        {
            try { lock( fileLock ) File.AppendAllText( file, text ); }
            catch( Exception ) { }
        }
    }

    // ---- the summary in the report

    internal static void Append( StringBuilder sb )
    {
        for( int i = JUDGE_AFTER - 1; i >= 0; i-- ) Judge( Kept( Time.frameCount - 1 - i ) );
        Flush( true );
        Release();
        var settings = HealthMetricsSettings.Current;
        sb.AppendLine( $"== Stutters (a frame over {settings.stutterRatio:0.##} times the usual one, and {settings.stutterMinMs:0.#} ms or more over it)" );
        sb.AppendLine( $"{stutters} in {judged} frames ({100f * stutters / Mathf.Max( 1, judged ):F1}%); a sleeping renderer and the first {SETTLE_FRAMES} frames of each scene are left out" );
        if( stutters == 0 ) { sb.AppendLine(); return; }
        sb.AppendLine( $"Every stutter: {path}" + ( written >= MAX_ROWS ? $" (the first {MAX_ROWS})" : "" ) );
        sb.AppendLine( $"On average {stutterExtra / stutters:F1} ms over the usual frame. Whose time it was:" );
        for( int i = 0; i < byCause.Length; i++ )
            if( byCause[i] > 0 ) sb.AppendLine( $"  {100f * byCause[i] / stutters,5:F1}%  {byCause[i],6}  {CAUSES[i]}" );
        AppendRhythm( sb );

        sb.AppendLine( "Where in Unity's loop the extra time was (ms over the usual, average; Wait holds the wait for the last frame's presentation):" );
        sb.Append( " " );
        for( int i = 0; i < PHASES; i++ ) sb.Append( $" {(Phase)i} {phaseExtra[i] / stutters:+0.00;-0.00;0.00}" );
        sb.AppendLine();

        sb.AppendLine( "By place:" );
        var sorted = new List<KeyValuePair<(string scene, string context), Place>>( places );
        sorted.Sort( ( a, b ) => b.Value.stutters.CompareTo( a.Value.stutters ) );
        foreach( var (key, place) in sorted )
            sb.AppendLine( $"  {100f * place.stutters / place.frames,5:F1}%  {place.stutters,6} of {place.frames,7} frames, worst {place.worst,7:F1} ms  {key.scene}  {key.context}" );

        sb.AppendLine( "What ran in the stutters more often than in the other frames (times more often; how late the stutter came after it), a lead rather than a proof:" );
        AppendSuspects( sb );
        sb.AppendLine();
    }

    static void AppendRhythm( StringBuilder sb )
    {
        if( gaps.Count < 10 ) return;
        var frames = new List<double>();
        var times = new List<double>();
        foreach( var gap in gaps ) { frames.Add( gap.frames ); times.Add( gap.ms ); }
        frames.Sort();
        times.Sort();
        double At( List<double> of, double share ) => of[(int)( ( of.Count - 1 ) * share )];
        var middle = At( times, .5 );
        var near = 0;
        foreach( var ms in times ) if( Math.Abs( ms - middle ) < middle * .25 ) near++;
        sb.AppendLine( $"Between two stutters: {middle:F0} ms ({1000 / Math.Max( 1, middle ):F1} a second), half of them {At( times, .25 ):F0} to {At( times, .75 ):F0} ms; {At( frames, .5 ):F0} frames, half of them {At( frames, .25 ):F0} to {At( frames, .75 ):F0}. " +
            $"{100f * near / times.Count:F0}% are within a quarter of the middle one ({( near > times.Count * .6f ? "a steady rhythm: something periodic" : "no steady rhythm" )})" );
    }

    static void AppendSuspects( StringBuilder sb )
    {
        var suspects = new List<(double lift, string line)>();
        foreach( var probe in HealthMetrics.Probes ) Suspect( suspects, probe.Name, " ms", probePresence, probe.Index );
        for( int i = 0; i < HealthMetrics.Counters.Count; i++ ) Suspect( suspects, HealthMetrics.Counters[i].Name, "", counterPresence, i );
        suspects.Sort( ( a, b ) => b.lift.CompareTo( a.lift ) );
        for( int i = 0; i < suspects.Count && i < 15; i++ ) sb.AppendLine( suspects[i].line );
        if( suspects.Count == 0 ) sb.AppendLine( "  nothing measured stands out" );
    }

    static void Suspect( List<(double, string)> into, string name, string unit, List<Presence> all, int index )
    {
        var others = judged - stutters;
        if( index >= all.Count || others <= 0 ) return;
        var seen = all[index];
        if( seen.ran == 0 ) return;
        var usually = (double)seen.ran / judged;
        var lag = 0;
        for( int i = 1; i < LAGS; i++ ) if( seen.stutterRan[i] > seen.stutterRan[lag] ) lag = i;
        var inStutters = (double)seen.stutterRan[lag] / stutters;
        var lift = inStutters / usually;
        var cost = seen.stutterSum / stutters;
        var otherCost = ( seen.sum - seen.stutterSum ) / others;
        // what runs every frame can only stand out by its cost
        var dearer = unit.Length > 0 ? cost - otherCost > .3 : cost > otherCost * 1.5;
        if( ( lift < 1.3 || seen.stutterRan[lag] < 5 ) && !dearer ) return;
        into.Add( (dearer ? Math.Max( lift, cost / Math.Max( .001, otherCost ) ) : lift,
            $"  {lift,5:F1}x  in {100 * inStutters,5:F1}% of the stutters, {100 * usually,5:F1}% of all frames, {( lag == 0 ? "same frame" : lag == 1 ? "1 frame before" : $"{lag} frames before" ),-15}  {cost:F3}{unit} in a stutter, {otherCost:F3}{unit} in the others  {name}") );
    }
}
#endif
