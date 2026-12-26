#if HEALTH_METRICS || UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

/// <summary>What the panel shows at one moment: the running game's numbers, or the README screenshot's made-up ones.</summary>
internal sealed class HealthMetricsSnapshot
{
    public struct Row
    {
        public string name;
        public bool part, idle;     // a part of the probe above it; not run for a while
        public double ms, peak;
        public int calls;
    }

    public string label;
    public float fps, avgMs, peakMs;
    public long mono, used, reserved;
    public int hitches;
    public double worstMs;
    public float[] history;         // frame times (ms), oldest first from cursor
    public int cursor;
    public readonly List<Row> rows = new();

    // CPU and GPU frame time (ms), smoothed and the peak of the last seconds; zero is no reading yet
    public bool timingAvailable;
    public double cpuMain, cpuMainPeak, cpuRender, cpuRenderPeak, gpu, gpuPeak;
}

/// <summary>
/// The panel's drawing, with IMGUI: the build, FPS and frame time, memory, a graph of the last frames against the target
/// and minimum FPS budgets, and the probes with a bar each. 1080p layout, scaled with the screen. Colors, budgets and
/// key names come from the settings it is given.
/// </summary>
internal sealed class HealthMetricsPanelView
{
    // the more the game shows through the panel, the fainter its rows, bars and graph, and the darker the text's
    // outline that keeps it readable; none of it on an opaque panel
    const float CLEAR_FILL_SCALE = .6f;
    const float OUTLINE_FROM = .95f, OUTLINE_FULL = .5f;
    static readonly Color SHADOW = new( 0, 0, 0, .85f );
    static readonly Color ROW = new( 1, 1, 1, .04f );
    static readonly Color LINE = new( 1, 1, 1, .08f );

    const float WIDTH = 540;
    const float PAD = 16;
    const float ROW_HEIGHT = 22;

    /// <summary>The hints name the pad's chords instead of the keys (the last input used was a pad).</summary>
    internal bool padHints;

    HealthMetricsSettings settings;
    float fillScale;
    Color outline;
    GUIStyle label;
    // applied to each rect and font here: scaling with GUI.matrix also scales the clipping of what holds the panel
    float scale;

    /// <summary>The 1080p layout's height for that many rows, without the margin around the panel.</summary>
    internal static float Height( int rows ) => PAD + 26 + 64 + 64 + 104 + 24 + rows * ROW_HEIGHT + 34 + PAD;

    /// <summary>Draws the panel at the top left of the current GUI space, scaled by that factor.</summary>
    internal void Draw( HealthMetricsSnapshot data, HealthMetricsSettings settings, bool details, float scale )
    {
        this.settings = settings;
        var opacity = Mathf.Clamp01( settings.opacity );
        fillScale = Mathf.Lerp( CLEAR_FILL_SCALE, 1, opacity );
        outline = SHADOW;
        outline.a *= Mathf.InverseLerp( OUTLINE_FROM, OUTLINE_FULL, opacity );
        var rows = data.rows;
        label ??= new GUIStyle( GUI.skin.label ) { richText = false, wordWrap = false, clipping = TextClipping.Clip, padding = new RectOffset() };

        this.scale = scale;

        var panel = new Rect( 20, 20, WIDTH, Height( rows.Count ) );
        var panelColor = settings.background;
        panelColor.a = opacity;
        Fill( panel, panelColor, 10, kept: true );
        Fill( new Rect( panel.x, panel.y + 10, 3, panel.height - 20 ), settings.accent, 1.5f, kept: true );

        var x = panel.x + PAD;
        var w = panel.width - PAD * 2;
        var y = panel.y + PAD;

        // header: the panel's name, the build it runs in
        Text( new Rect( x, y, w, 22 ), "HEALTH METRICS", settings.title, 15, FontStyle.Bold );
        Text( new Rect( x, y + 2, w, 22 ), data.label, settings.muted, 12, FontStyle.Normal, TextAnchor.UpperRight );
        y += 26;
        Fill( new Rect( x, y, w, 1 ), LINE );
        y += 10;

        // stats: FPS large, then frame time, memory, hitches
        var fpsColor = Grade( data.avgMs );
        Text( new Rect( x, y - 4, 96, 40 ), Mathf.RoundToInt( data.fps ).ToString(), fpsColor, 34, FontStyle.Bold );
        Text( new Rect( x, y + 36, 96, 14 ), "FPS", settings.muted, 10, FontStyle.Bold );
        var column = ( w - 104 ) / 3;
        var cx = x + 104;
        Stat( new Rect( cx, y, column, 50 ), "FRAME", $"{data.avgMs:F1} ms", $"peak {data.peakMs:F1} ms", Grade( data.peakMs ) );
        Stat( new Rect( cx + column, y, column, 50 ), "MEMORY", Bytes( data.used ), $"mono {Bytes( data.mono )} · of {Bytes( data.reserved )}", settings.text );
        var hitches = data.hitches;
        Stat( new Rect( cx + column * 2, y, column, 50 ), "HITCHES", hitches.ToString(), $"worst {data.worstMs:F0} ms", hitches > 0 ? settings.warning : settings.text );
        y += 64;

        // where the frame goes: the CPU's main and render threads and the GPU, against the same budgets
        column = w / 3;
        if( data.timingAvailable )
        {
            TimingStat( new Rect( x, y, column, 50 ), "CPU MAIN", data.cpuMain, data.cpuMainPeak );
            TimingStat( new Rect( x + column, y, column, 50 ), "CPU RENDER", data.cpuRender, data.cpuRenderPeak );
            TimingStat( new Rect( x + column * 2, y, column, 50 ), "GPU", data.gpu, data.gpuPeak );
        }
        else
        {
            Stat( new Rect( x, y, column, 50 ), "CPU MAIN", "n/a", "no frame timing", settings.muted );
            Stat( new Rect( x + column, y, column, 50 ), "CPU RENDER", "n/a", "enable Frame Timing Stats", settings.muted );
            Stat( new Rect( x + column * 2, y, column, 50 ), "GPU", "n/a", "in Player Settings", settings.muted );
        }
        y += 64;

        // the last frames against the target and minimum budgets; the graph's top is half again the minimum's
        var graph = new Rect( x, y, w, 90 );
        Fill( graph, ROW, 4 );
        var graphMax = Mathf.Max( settings.MinimumMs, settings.TargetMs ) * 1.5f;
        Budget( graph, graphMax, settings.TargetMs, settings.targetFps );
        Budget( graph, graphMax, settings.MinimumMs, settings.minimumFps );
        var bar = graph.width / data.history.Length;
        for( int i = 0; i < data.history.Length; i++ )
        {
            var ms = data.history[( data.cursor + i ) % data.history.Length];
            if( ms <= 0 ) continue;
            var h = Mathf.Min( 1, ms / graphMax ) * graph.height;
            var color = Grade( ms );
            color.a = .85f;
            Fill( new Rect( graph.x + i * bar, graph.yMax - h, Mathf.Max( 1, bar - .5f ), h ), color );
        }
        y += 104;

        // the probes, heaviest first
        Text( new Rect( x, y, w, 16 ), "SYSTEM", settings.muted, 10, FontStyle.Bold );
        Text( new Rect( x + w - 200, y, 60, 16 ), "AVG", settings.muted, 10, FontStyle.Bold, TextAnchor.UpperRight );
        Text( new Rect( x + w - 132, y, 60, 16 ), "PEAK", settings.muted, 10, FontStyle.Bold, TextAnchor.UpperRight );
        Text( new Rect( x + w - 60, y, 60, 16 ), "CALLS", settings.muted, 10, FontStyle.Bold, TextAnchor.UpperRight );
        y += 20;
        var heaviest = 0.0;
        foreach( var probe in rows ) if( !probe.part && !probe.idle && probe.ms > heaviest ) heaviest = probe.ms;
        for( int i = 0; i < rows.Count; i++ )
        {
            var probe = rows[i];
            var row = new Rect( x, y, w, ROW_HEIGHT - 2 );
            if( i % 2 == 0 ) Fill( row, ROW, 3 );
            var indent = probe.part ? 16 : 0;
            var nameWidth = w - 210 - indent;
            // the bar under the name: its share of the heaviest probe, colored by the system budgets
            var share = heaviest > 0 ? Mathf.Min( 1, (float)( probe.ms / heaviest ) ) : 0;
            var barColor = Load( probe.ms );
            barColor.a = probe.idle ? .15f : .35f;
            Fill( new Rect( row.x + 6 + indent, row.y + 3, Mathf.Max( 2, ( nameWidth - 12 ) * share ), row.height - 6 ), barColor, 2 );
            var nameColor = probe.idle || probe.part ? settings.muted : settings.text;
            Text( new Rect( row.x + 10 + indent, row.y + 3, nameWidth, row.height ), probe.name, nameColor, 12, FontStyle.Normal );
            Text( new Rect( x + w - 200, row.y + 3, 60, row.height ), Ms( probe.ms ), probe.idle ? settings.muted : Load( probe.ms ), 12, FontStyle.Bold, TextAnchor.UpperRight );
            Text( new Rect( x + w - 132, row.y + 3, 60, row.height ), Ms( probe.peak ), settings.muted, 12, FontStyle.Normal, TextAnchor.UpperRight );
            Text( new Rect( x + w - 60, row.y + 3, 56, row.height ), probe.idle ? "–" : probe.calls.ToString(), settings.muted, 12, FontStyle.Normal, TextAnchor.UpperRight );
            y += ROW_HEIGHT;
        }

        // keys
        y += 10;
        // the device used last, and its way: one button cycling, or show / hide and the parts
        var keyX = Key( x, y, padHints ? settings.PanelChordName : settings.panelKey.ToString() );
        if( padHints ? settings.PadHasParts : settings.KeysHaveParts )
        {
            keyX = Hint( keyX, y, "hide" );
            keyX = Key( keyX + 12, y, padHints ? settings.DetailsChordName : settings.detailsKey.ToString() );
            Hint( keyX, y, details ? "hide parts" : "show parts" );
        }
        else Hint( keyX, y, details ? "hide" : "show parts" );
        Text( new Rect( x, y + 2, w, 18 ), "ms per frame, averaged", settings.muted, 11, FontStyle.Italic, TextAnchor.UpperRight );
    }

    /// <summary>Draws every plain character in the probes' two styles, so names and numbers that show later are ready.</summary>
    internal void WarmText()
    {
        var all = new char['~' - ' ' + 1];
        for( int i = 0; i < all.Length; i++ ) all[i] = (char)( ' ' + i );
        var text = new string( all );
        Text( new Rect( 0, 0, 1000, ROW_HEIGHT ), text, settings.text, 12, FontStyle.Normal );
        Text( new Rect( 0, 0, 1000, ROW_HEIGHT ), text, settings.text, 12, FontStyle.Bold );
    }

    void Stat( Rect at, string title, string value, string note, Color color )
    {
        Text( new Rect( at.x, at.y, at.width, 14 ), title, settings.muted, 10, FontStyle.Bold );
        Text( new Rect( at.x, at.y + 13, at.width, 22 ), value, color, 17, FontStyle.Bold );
        Text( new Rect( at.x, at.y + 36, at.width, 14 ), note, settings.muted, 10, FontStyle.Normal );
    }

    void TimingStat( Rect at, string title, double ms, double peak )
    {
        if( ms <= 0 ) Stat( at, title, "–", "no reading yet", settings.muted );
        else Stat( at, title, $"{ms:F1} ms", $"peak {peak:F1} ms", Grade( (float)peak ) );
    }

    void Budget( Rect graph, float graphMax, float ms, int fps )
    {
        var y = graph.yMax - ms / graphMax * graph.height;
        Fill( new Rect( graph.x, y, graph.width, 1 ), new Color( 1, 1, 1, .18f ) );
        Text( new Rect( graph.xMax - 50, y - 13, 46, 12 ), $"{fps} FPS", settings.muted, 9, FontStyle.Bold, TextAnchor.UpperRight );
    }

    float Key( float x, float y, string key )
    {
        label.fontSize = FontSize( 10 );
        label.fontStyle = FontStyle.Bold;
        var r = new Rect( x, y, Mathf.Max( 26, label.CalcSize( new GUIContent( key ) ).x / scale + 12 ), 18 );
        Fill( r, LINE, 4 );
        Fill( new Rect( r.x, r.yMax - 2, r.width, 2 ), new Color( 1, 1, 1, .12f ), 1 );
        Text( new Rect( r.x, r.y + 2, r.width, 16 ), key, settings.text, 10, FontStyle.Bold, TextAnchor.UpperCenter );
        return r.xMax + 6;
    }

    float Hint( float x, float y, string text )
    {
        Text( new Rect( x, y + 2, 120, 18 ), text, settings.muted, 11, FontStyle.Normal );
        return x + label.CalcSize( new GUIContent( text ) ).x / scale;
    }

    // from the 1080p layout to the screen
    Rect Scaled( Rect at ) => new( at.x * scale, at.y * scale, at.width * scale, at.height * scale );

    int FontSize( int size ) => Mathf.Max( 1, Mathf.RoundToInt( size * scale ) );

    void Text( Rect at, string text, Color color, int size, FontStyle style, TextAnchor anchor = TextAnchor.UpperLeft )
    {
        label.fontSize = FontSize( size );
        label.fontStyle = style;
        label.alignment = anchor;
        if( outline.a > .01f )
        {
            // a dark outline: readable over the game once the panel lets it through
            label.normal.textColor = outline;
            for( int dx = -1; dx <= 1; dx++ )
                for( int dy = -1; dy <= 1; dy++ )
                    if( dx != 0 || dy != 0 ) GUI.Label( Scaled( new Rect( at.x + dx, at.y + dy, at.width, at.height ) ), text, label );
        }
        label.normal.textColor = color;
        GUI.Label( Scaled( at ), text, label );
    }

    // the rows, bars and graph fade with the panel (kept: the panel and its stripe, already set)
    void Fill( Rect at, Color color, float radius = 0, bool kept = false )
    {
        if( !kept ) color.a *= fillScale;
        GUI.DrawTexture( Scaled( at ), Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, color, 0, radius * scale );
    }

    // a frame: good inside the target budget, warning inside the minimum, bad beyond
    Color Grade( float ms ) => ms <= settings.TargetMs + .5f ? settings.good : ms <= settings.MinimumMs ? settings.warning : settings.bad;

    // one system's cost per frame
    Color Load( double ms ) => ms < settings.systemWarningMs ? settings.good : ms < settings.systemBadMs ? settings.warning : settings.bad;

    static string Ms( double ms ) => ms >= 10 ? ms.ToString( "F1" ) : ms >= 1 ? ms.ToString( "F2" ) : ms.ToString( "F3" );

    static string Bytes( long bytes )
    {
        const double MB = 1024 * 1024;
        return bytes >= 1024 * MB ? $"{bytes / ( 1024 * MB ):F2} GB" : $"{bytes / MB:F0} MB";
    }
}
#endif
