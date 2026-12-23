using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.SceneManagement;

[assembly: InternalsVisibleTo( "K10.HealthMetrics.Editor" )]

/// <summary>
/// Health metrics: how the game runs on a player's machine, compiled only with the HEALTH_METRICS define (add it to
/// the build profile meant for measuring). Without it every call here vanishes, its arguments included: other
/// builds carry no weight. Its own assembly (K10.HealthMetrics): it knows nothing of the game or of K10.
/// - Event( key ) / EventEnd( key ): one-off timings (loads, saves). Keys are constants.
/// - A Probe per system, a static readonly field of the class it measures: Begin() / End() around a per-frame method.
///   Every instance adds into the same probe (six cars into "Car.FixedUpdate"). A probe can name a parent it is a part of.
/// - Record( key, ms ): an event that something else timed.
/// - A Counter for what is counted rather than timed (messages sent, objects drawn), and SetContext for what the game was
///   doing: both go with every stutter (HealthMetricsStutters), as do the probes.
/// - SetLabel: what names the build in the panel and the report. By default the version, with the build code when
///   Unity Shipyard stamped one (StreamingAssets/build_info.txt).
/// F3 shows the panel (HealthMetricsPanel). Colors, frame budgets and keys: Project Settings → K10 → Health Metrics. At quit, the report (build, machine, frame times, hitches, probes, events)
/// goes to health-metrics_*.txt beside Player.log, and every stutter to stutters_*.csv.
/// </summary>
public static class HealthMetrics
{
    public const string DEFINE = "HEALTH_METRICS";

    [Conditional( DEFINE )]
    public static void Event( string key )
    {
#if HEALTH_METRICS
        lock( events ) running[key] = Stopwatch.GetTimestamp();
#endif
    }

    [Conditional( DEFINE )]
    public static void EventEnd( string key )
    {
#if HEALTH_METRICS
        long started;
        lock( events ) if( !running.Remove( key, out started ) ) return;
        var ms = ( Stopwatch.GetTimestamp() - started ) * 1000.0 / Stopwatch.Frequency;
        Add( key, ms );
        UnityEngine.Debug.Log( $"📊 <color={NAMES}>{key}</color> took <color={NUMBERS}>{ms:N1} ms</color>" );
#endif
    }

    /// <summary>An event something else timed (another library's own measure): in the report with the others.</summary>
    [Conditional( DEFINE )]
    public static void Record( string key, double ms )
    {
#if HEALTH_METRICS
        Add( key, ms );
#endif
    }

    /// <summary>What names the build in the panel and the report, e.g. a version with its build code.</summary>
    [Conditional( DEFINE )]
    public static void SetLabel( System.Func<string> label )
    {
#if HEALTH_METRICS
        labelSource = label;
#endif
    }

    /// <summary>
    /// What the game is doing, in a few words (hosting, the race's phase), written with every stutter and used to group
    /// them in the report. Asked twice a second: return one of a few fixed texts, not a changing number.
    /// </summary>
    [Conditional( DEFINE )]
    public static void SetContext( System.Func<string> context )
    {
#if HEALTH_METRICS
        HealthMetricsStutters.ContextSource = context;
#endif
    }

    /// <summary>Something counted per frame, a static readonly field like a probe. Main thread only.</summary>
    public sealed class Counter
    {
        public readonly string Name;
        internal double InFrame { get; private set; }

        public Counter( string name )
        {
            Name = name;
#if HEALTH_METRICS
            Counters.Add( this );
#endif
        }

        [Conditional( DEFINE )]
        public void Add( double amount = 1 ) => InFrame += amount;

        internal void Clear() => InFrame = 0;
    }

    /// <summary>
    /// The average per frame and the peak of the last seconds, both over the same stretch (the current half of the window
    /// and the one before it), so the average can never read above the peak, and a slow first sample leaves after a few
    /// seconds. What runs every third frame weighs a third on the average, its full cost on the peak.
    /// </summary>
    internal struct RecentStat
    {
        // the two halves together cover 1.5 to 3 seconds
        const float HALF_WINDOW = 1.5f;

        double sum, peak, lastSum, lastPeak;
        int samples, lastSamples;
        float halfEnd;

        internal double AverageMs => samples + lastSamples > 0 ? ( sum + lastSum ) / ( samples + lastSamples ) : 0;
        internal double PeakMs => System.Math.Max( peak, lastPeak );

        // frames: how many frames went by until the next sample (this one included)
        internal void Add( double ms, float now, int frames = 1 )
        {
            if( now >= halfEnd )
            {
                // after a pause longer than the window, what came before it is old news
                var stale = now >= halfEnd + HALF_WINDOW;
                lastSum = stale ? 0 : sum;
                lastPeak = stale ? 0 : peak;
                lastSamples = stale ? 0 : samples;
                sum = peak = 0;
                samples = 0;
                halfEnd = now + HALF_WINDOW;
                if( stale ) frames = 1;
            }
            sum += ms;
            samples += frames;
            if( ms > peak ) peak = ms;
        }
    }

    public sealed class Probe
    {
        public readonly string Name;
        /// <summary>The probe this one measures a part of (shown under it with the panel's details on).</summary>
        public readonly Probe Parent;
        /// <summary>Its place among the probes, in the order they were made.</summary>
        internal readonly int Index;

        long started;
        int frame = -1;
        double frameMs, totalMs, worstFrameMs;
        int calls, frames, frameCalls;

        // what the panel shows: the last frame it ran in, the average per frame and the peak of the last seconds it ran
        internal double LastMs { get; private set; }
        internal double AverageMs => recent.AverageMs;
        internal double PeakMs => recent.PeakMs;
        internal int LastCalls { get; private set; }
        internal int Frame => frame;
        RecentStat recent;

        public Probe( string name, Probe parent = null )
        {
            Name = name;
            Parent = parent;
#if HEALTH_METRICS
            lock( probes )
            {
                Index = probes.Count;
                probes.Add( this );
            }
#endif
        }

        [Conditional( DEFINE )]
        public void Begin() => started = Stopwatch.GetTimestamp();

        [Conditional( DEFINE )]
        public void End()
        {
            var ms = ( Stopwatch.GetTimestamp() - started ) * 1000.0 / Stopwatch.Frequency;
            var now = Time.frameCount;
            if( now != frame ) { CloseFrame( now - frame ); frame = now; }
            frameMs += ms;
            totalMs += ms;
            calls++;
            frameCalls++;
        }

        // framesSince: frames from the one it last ran in to the one it runs in now
        void CloseFrame( int framesSince )
        {
            if( frame < 0 ) return;
            frames++;
            if( frameMs > worstFrameMs ) worstFrameMs = frameMs;
            LastMs = frameMs;
            LastCalls = frameCalls;
            recent.Add( frameMs, Time.realtimeSinceStartup, framesSince );
            frameMs = 0;
            frameCalls = 0;
        }

        internal void Reset()
        {
            frame = -1;
            frameMs = totalMs = worstFrameMs = 0;
            calls = frames = frameCalls = 0;
            LastMs = 0;
            LastCalls = 0;
            recent = default;
        }

        internal void Append( StringBuilder sb, int sessionFrames )
        {
            CloseFrame( 1 );
            frame = -1;
            if( calls == 0 ) return;
            var perFrame = totalMs / Mathf.Max( 1, sessionFrames );
            var perActive = totalMs / Mathf.Max( 1, frames );
            var name = Parent != null ? "  " + Name : Name;
            sb.AppendLine( $"{perFrame,9:F3} {perActive,9:F3} {worstFrameMs,9:F3} {totalMs,11:F1} {calls,10} {frames,8}  {name}" );
        }

        internal double MsInFrame( int number ) => frame == number ? frameMs : 0;
        internal double TotalMs => totalMs;
    }

#if HEALTH_METRICS
    // console colors (the same as K10's Colors.Console, written out: this assembly does not know K10)
    const string NAMES = "#FFD700";
    const string NUMBERS = "#87CEFA";
    const string SUCCESS = "#98FB98";
    const string DANGER = "#DC143C";

    static System.Func<string> labelSource;
    static string stampedLabel;
    internal static string Label => labelSource?.Invoke() ?? ( stampedLabel ??= StampedLabel() );

    // Unity Shipyard writes the build code to this file: read when it is there, without knowing the tool
    static string StampedLabel()
    {
        if( Application.isEditor ) return $"{Application.version} (editor)";
        try
        {
            var stamp = Path.Combine( Application.streamingAssetsPath, "build_info.txt" );
            if( File.Exists( stamp ) ) return $"{Application.version} ({File.ReadAllText( stamp ).Trim()})";
        }
        catch( System.Exception ) { }
        return Application.version;
    }

    static void Add( string key, double ms )
    {
        lock( events )
        {
            events.TryGetValue( key, out var stats );
            events[key] = ( stats.total + ms, stats.calls + 1, System.Math.Max( stats.worst, ms ) );
        }
    }

    static readonly List<Probe> probes = new();
    internal static List<Probe> Probes => probes;
    internal static readonly List<Counter> Counters = new();
    static readonly Dictionary<string, long> running = new();
    static readonly Dictionary<string, (double total, int calls, double worst)> events = new();

    /// <summary>The last frames' durations (ms), oldest first from FrameCursor: the panel's graph.</summary>
    internal const int HISTORY = 240;
    internal static readonly float[] FrameHistory = new float[HISTORY];
    internal static int FrameCursor;
    internal static int Hitches => sessionHitches;
    internal static double WorstMs => worstMs;
    static int sessionHitches;
    static readonly List<SlowFrame> hitches = new( MAX_HITCHES );
    // Keep smaller, recurring spikes visible even in sessions with long loading frames.
    const int SLOW_PER_SCENE = 8;
    static readonly Dictionary<string, List<SlowFrame>> slowByScene = new();
    static readonly SlowFrame[] awaitingGpu = new SlowFrame[32];
    static readonly FrameTiming[] timings = new FrameTiming[8];
    static bool frameTiming, gpuTiming;
    static int sampledFrame = -1, fixedSteps;
    static Scene sampledScene;
    static string sceneName;
    static long heapUsed, previousTick, frameTick;
    static int collections;
    static Unity.Profiling.ProfilerRecorder gcAlloc;

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    // Mono's Stopwatch starts at process launch. FrameTiming uses the raw Windows performance counter.
    [System.Runtime.InteropServices.DllImport( "kernel32.dll" )]
    static extern bool QueryPerformanceCounter( out long value );
#endif

    /// <summary>One measure of the frame timing (ms): the average and the peak of the last seconds, like a probe, and the session's average and worst.</summary>
    internal sealed class TimeStat
    {
        RecentStat recent;
        double total;
        int samples;

        internal double RecentMs => recent.AverageMs;
        internal double PeakMs => recent.PeakMs;
        internal double WorstMs { get; private set; }
        internal double AverageMs => samples > 0 ? total / samples : 0;
        internal bool Seen => samples > 0;

        // zero or less is no reading (the GPU's arrives a few frames late)
        internal void Add( double ms )
        {
            if( ms <= 0 ) return;
            samples++;
            total += ms;
            if( ms > WorstMs ) WorstMs = ms;
            recent.Add( ms, Time.realtimeSinceStartup );
        }

        internal void Reset()
        {
            recent = default;
            total = 0;
            samples = 0;
            WorstMs = 0;
        }
    }

    /// <summary>Whether Unity reports frame timings here: always in the editor and development builds, else with Player Settings → Frame Timing Stats.</summary>
    internal static bool FrameTimingAvailable => frameTiming;
    internal static readonly TimeStat CpuMain = new(), CpuRender = new(), Gpu = new();

    sealed class SlowFrame
    {
        public int number, steps;
        public string scene;
        public float time, ms;
        public long bytes, heapDelta, earliestTick, latestTick;
        public int collections;
        public double gpuMs, cpuMainMs, cpuRenderMs;
        readonly (Probe probe, double ms)[] top = new (Probe, double)[3];

        public void Rank( Probe probe )
        {
            if( probe.Parent != null ) return;
            var candidate = (probe, probe.MsInFrame( number ));
            for( int i = 0; i < top.Length; i++ )
                if( candidate.Item2 > top[i].ms ) (top[i], candidate) = (candidate, top[i]);
        }

        readonly (Probe probe, double ms)[] parts = new (Probe, double)[3];

        public void RankPart( Probe probe )
        {
            if( probe.Parent == null ) return;
            for( int i = 0; i < top.Length; i++ )
            {
                if( top[i].probe != probe.Parent ) continue;
                double cost = probe.MsInFrame( number );
                if( cost > parts[i].ms ) parts[i] = (probe, cost);
                break;
            }
        }

        public void Append( StringBuilder sb )
        {
            var gpu = gpuMs > 0 ? gpuMs.ToString( "F2" ) : "n/a";
            var cpu = cpuMainMs > 0 ? $"{cpuMainMs:F2}/{( cpuRenderMs > 0 ? cpuRenderMs.ToString( "F2" ) : "n/a" )}" : "n/a";
            string allocation = bytes >= 0 ? $"GCAlloc={bytes} B" : "GCAlloc=n/a";
            sb.Append( $"  #{number} {time:F2}s  {scene}  {ms:F2} ms  fixed={steps}  {allocation}  heapDelta={heapDelta} B  gen0GC={collections}  GPU={gpu} ms  CPU main/render={cpu} ms" );
            for( int i = 0; i < top.Length && top[i].probe != null; i++ )
            {
                sb.Append( $"  {top[i].probe.Name} {top[i].ms:F2} ms" );
                if( parts[i].probe != null ) sb.Append( $" ({parts[i].probe.Name} {parts[i].ms:F2} ms)" );
            }
            sb.AppendLine();
        }
    }
    const int MAX_HITCHES = 40;
    static int sessionFrames, overTarget, overMinimum;
    static double sessionMs, worstMs;
    static float startTime;

    [RuntimeInitializeOnLoadMethod( RuntimeInitializeLoadType.SubsystemRegistration )]
    static void ResetStatics()
    {
        lock( probes ) foreach( var probe in probes ) probe.Reset();
        lock( events ) { running.Clear(); events.Clear(); }
        if( gcAlloc.Valid ) gcAlloc.Dispose();
        hitches.Clear();
        slowByScene.Clear();
        System.Array.Clear( awaitingGpu, 0, awaitingGpu.Length );
        sampledFrame = -1;
        fixedSteps = 0;
        sceneName = null;
        frameTick = previousTick = 0;
        sessionFrames = overTarget = overMinimum = sessionHitches = 0;
        HealthMetricsSettings.Reload();
        HealthMetricsStutters.Reset();
        sessionMs = worstMs = 0;
        CpuMain.Reset();
        CpuRender.Reset();
        Gpu.Reset();
        stampedLabel = null;
        System.Array.Clear( FrameHistory, 0, HISTORY );
        FrameCursor = 0;
    }

    [RuntimeInitializeOnLoadMethod( RuntimeInitializeLoadType.BeforeSceneLoad )]
    static void Install()
    {
        startTime = Time.realtimeSinceStartup;
        var go = new GameObject( "📊 Health Metrics" );
        Object.DontDestroyOnLoad( go );
        go.AddComponent<HealthMetricsPanel>();
        // Sample after Unity updates the clock and before any fixed steps or scripts for the new frame.
        var loop = UnityEngine.LowLevel.PlayerLoop.GetCurrentPlayerLoop();
        for( int i = 0; i < loop.subSystemList.Length; i++ )
        {
            ref var phase = ref loop.subSystemList[i];
            if( phase.type != typeof( UnityEngine.PlayerLoop.EarlyUpdate ) ) continue;
            var systems = new List<UnityEngine.LowLevel.PlayerLoopSystem>( phase.subSystemList );
            systems.RemoveAll( system => system.type == typeof( HealthMetrics ) );
            systems.Insert( 0, new UnityEngine.LowLevel.PlayerLoopSystem { type = typeof( HealthMetrics ), updateDelegate = SampleFrame } );
            phase.subSystemList = systems.ToArray();
            break;
        }
        HealthMetricsStutters.AddClocks( ref loop );
        UnityEngine.LowLevel.PlayerLoop.SetPlayerLoop( loop );
        HealthMetricsStutters.Install( LogFolder );
        frameTiming = FrameTimingManager.IsFeatureEnabled();
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        // matching a timing to a slow frame needs the Windows performance counter
        gpuTiming = frameTiming && FrameTimingManager.GetCpuTimerFrequency() > 0;
#endif
        gcAlloc = Unity.Profiling.ProfilerRecorder.StartNew( Unity.Profiling.ProfilerCategory.Memory, "GC Allocated In Frame" );
        Application.quitting -= WriteReport;
        Application.quitting += WriteReport;
        UnityEngine.Debug.Log( $"📊 <color={NAMES}>Health metrics</color> <color={SUCCESS}>on</color>: <color={NUMBERS}>{HealthMetricsSettings.Current.panelKey}</color> panel, <color={NUMBERS}>{HealthMetricsSettings.Current.detailsKey}</color> details" );
    }

    internal static void CountFixedStep() => fixedSteps++;

    static void SampleFrame()
    {
        int now = Time.frameCount;
        if( now == sampledFrame ) return;
        HealthMetricsStutters.EnterEarlyUpdate();
        long tick = 0;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        if( gpuTiming ) QueryPerformanceCounter( out tick );
#endif
        long bytes = gcAlloc.Valid && gcAlloc.Count > 0 ? gcAlloc.LastValue : -1;
        long heap = UnityEngine.Profiling.Profiler.GetMonoUsedSizeLong();
        int gc = System.GC.CollectionCount( 0 );
        if( sampledFrame == now - 1 && now >= 3 ) RecordFrame( bytes, heap - heapUsed, gc - collections );
        HealthMetricsStutters.ClearPhases();
        fixedSteps = 0;
        sampledFrame = now;
        previousTick = frameTick;
        frameTick = tick;
        var scene = SceneManager.GetActiveScene();
        if( sceneName == null || scene != sampledScene )
        {
            sampledScene = scene;
            sceneName = scene.name ?? "(no active scene)";
        }
        if( frameTiming ) ReadFrameTimings();
        heapUsed = heap;
        collections = gc;
    }

    // Newest timing first. The GPU's time arrives a few frames late (zero until then), so each measure reads the newest timing that has it.
    static void ReadFrameTimings()
    {
        FrameTimingManager.CaptureFrameTimings();
        uint count = FrameTimingManager.GetLatestTimings( (uint)timings.Length, timings );
        double cpuMain = 0, cpuRender = 0, gpu = 0;
        for( int i = 0; i < count; i++ )
        {
            var timing = timings[i];
            if( cpuMain <= 0 ) cpuMain = timing.cpuMainThreadFrameTime;
            if( cpuRender <= 0 ) cpuRender = timing.cpuRenderThreadFrameTime;
            if( gpu <= 0 ) gpu = timing.gpuFrameTime;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if( !gpuTiming ) continue;
            HealthMetricsStutters.Match( timing );
            long start = (long)timing.frameStartTimestamp;
            foreach( var frame in awaitingGpu )
            {
                if( frame == null || start <= frame.earliestTick || start > frame.latestTick ) continue;
                if( timing.gpuFrameTime > 0 ) frame.gpuMs = timing.gpuFrameTime;
                if( timing.cpuMainThreadFrameTime > 0 ) frame.cpuMainMs = timing.cpuMainThreadFrameTime;
                if( timing.cpuRenderThreadFrameTime > 0 ) frame.cpuRenderMs = timing.cpuRenderThreadFrameTime;
            }
#endif
        }
        CpuMain.Add( cpuMain );
        CpuRender.Add( cpuRender );
        Gpu.Add( gpu );
    }

    static void RecordFrame( long bytes, long heapDelta, int collections )
    {
        var ms = Time.unscaledDeltaTime * 1000f;
        FrameHistory[FrameCursor] = ms;
        FrameCursor = ( FrameCursor + 1 ) % HISTORY;
        sessionFrames++;
        sessionMs += ms;
        if( ms > worstMs ) worstMs = ms;
        var settings = HealthMetricsSettings.Current;
        if( ms > settings.TargetMs ) overTarget++;
        if( ms > settings.MinimumMs ) overMinimum++;
        if( ms > settings.hitchMs ) sessionHitches++;
        HealthMetricsStutters.Record( sampledFrame, sceneName, Time.realtimeSinceStartup - startTime, ms, fixedSteps, collections, heapDelta, previousTick, frameTick );
        bool keepHitch = ms > settings.hitchMs && hitches.Count < MAX_HITCHES;
        if( !slowByScene.TryGetValue( sceneName, out var slow ) )
            slowByScene.Add( sceneName, slow = new List<SlowFrame>( SLOW_PER_SCENE ) );
        bool keepSlow = slow.Count < SLOW_PER_SCENE || ms > slow[slow.Count - 1].ms;
        if( !keepHitch && !keepSlow ) return;
        var frame = new SlowFrame { number = sampledFrame, time = Time.realtimeSinceStartup - startTime,
            scene = sceneName, ms = ms, steps = fixedSteps, bytes = bytes, heapDelta = heapDelta, collections = collections, earliestTick = previousTick, latestTick = frameTick };
        lock( probes )
        {
            foreach( var probe in probes ) frame.Rank( probe );
            foreach( var probe in probes ) frame.RankPart( probe );
        }
        if( gpuTiming ) awaitingGpu[sampledFrame % awaitingGpu.Length] = frame;
        if( keepHitch ) hitches.Add( frame );
        if( keepSlow )
        {
            if( slow.Count == SLOW_PER_SCENE ) slow.RemoveAt( slow.Count - 1 );
            int index = 0;
            while( index < slow.Count && slow[index].ms >= ms ) index++;
            slow.Insert( index, frame );
        }
    }

    static string LogFolder
    {
        get
        {
            var folder = Path.GetDirectoryName( Application.consoleLogPath );
            return string.IsNullOrEmpty( folder ) ? Application.persistentDataPath : folder;
        }
    }

    static void WriteReport()
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine( $"{Application.productName} health metrics {Label}" );
            sb.AppendLine( $"Written {System.DateTime.Now:yyyy-MM-dd HH:mm:ss}, session {Time.realtimeSinceStartup - startTime:N0}s" );
            sb.AppendLine( $"Machine: {SystemInfo.processorType} ({SystemInfo.processorCount} threads), {SystemInfo.systemMemorySize} MB, {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsMemorySize} MB, {SystemInfo.graphicsDeviceType}), {SystemInfo.operatingSystem}" );
            sb.AppendLine( $"Screen: {Screen.width}x{Screen.height} @ {Screen.currentResolution.refreshRateRatio.value:N0} Hz, vSync {QualitySettings.vSyncCount}, quality {QualitySettings.names[QualitySettings.GetQualityLevel()]}" );
            sb.AppendLine();
            sb.AppendLine( $"Frame timing capture: {( frameTiming ? "enabled" : "unavailable" )}, slow-frame GPU matching: {( gpuTiming ? "on" : "off" )}, target FPS at quit: {Application.targetFrameRate}" );
            sb.AppendLine( "== Frames" );
            var avg = sessionMs / Mathf.Max( 1, sessionFrames );
            sb.AppendLine( $"{sessionFrames} frames, average {avg:F2} ms ({1000 / Mathf.Max( .001f, (float)avg ):N0} fps), worst {worstMs:F1} ms" );
            var settings = HealthMetricsSettings.Current;
            if( frameTiming )
            {
                void Line( string name, TimeStat stat ) => sb.AppendLine( stat.Seen ? $"{name}: average {stat.AverageMs:F2} ms, worst {stat.WorstMs:F1} ms" : $"{name}: no reading" );
                Line( "CPU main thread", CpuMain );
                Line( "CPU render thread", CpuRender );
                Line( "GPU", Gpu );
            }
            else sb.AppendLine( "CPU/GPU frame time: unavailable (turn on Player Settings → Other → Frame Timing Stats)" );
            sb.AppendLine( $"Over {settings.TargetMs:F1} ms: {overTarget} ({100f * overTarget / Mathf.Max( 1, sessionFrames ):F1}%), over {settings.MinimumMs:F1} ms: {overMinimum} ({100f * overMinimum / Mathf.Max( 1, sessionFrames ):F1}%)" );
            sb.AppendLine( $"Hitches over {settings.hitchMs} ms: {sessionHitches} (the first {MAX_HITCHES} listed)" );
            foreach( var frame in hitches ) frame.Append( sb );
            sb.AppendLine( $"Slowest {SLOW_PER_SCENE} frames per scene (top CPU probes, allocation counter when available, net managed heap change, gen-0 collections and matched GPU time)" );
            foreach( var sceneFrames in slowByScene.Values )
                foreach( var frame in sceneFrames ) frame.Append( sb );
            sb.AppendLine();
            HealthMetricsStutters.Append( sb );
            sb.AppendLine( "== Probes (ms)" );
            sb.AppendLine( " perFrame perActive  worstFrm       total      calls   frames  probe" );
            lock( probes )
            {
                probes.Sort( ( a, b ) => b.TotalMs.CompareTo( a.TotalMs ) );
                foreach( var probe in probes ) probe.Append( sb, sessionFrames );
            }
            sb.AppendLine();
            sb.AppendLine( "== Events (ms)" );
            sb.AppendLine( "    total    calls  average    worst  event" );
            lock( events )
            {
                var sorted = new List<KeyValuePair<string, (double total, int calls, double worst)>>( events );
                sorted.Sort( ( a, b ) => b.Value.total.CompareTo( a.Value.total ) );
                foreach( var (key, stats) in sorted )
                    sb.AppendLine( $"{stats.total,9:F1} {stats.calls,8} {stats.total / stats.calls,8:F1} {stats.worst,8:F1}  {key}" );
            }

            var path = Path.Combine( LogFolder, $"health-metrics_{System.DateTime.Now:yyMMdd-HHmmss}.txt" );
            File.WriteAllText( path, sb.ToString() );
            UnityEngine.Debug.Log( $"📊 <color={NAMES}>Health metrics</color> report written: <color={NAMES}>{path}</color>" );
        }
        catch( System.Exception e )
        {
            UnityEngine.Debug.LogWarning( $"📊 <color={NAMES}>Health metrics</color> report <color={DANGER}>failed</color>: {e.Message}" );
        }
    }
#endif
}
