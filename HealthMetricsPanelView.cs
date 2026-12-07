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
}

/// <summary>
/// The panel's drawing, with IMGUI: the build, FPS and frame time, memory, a graph of the last frames against the 60 and
/// 30 FPS budgets, and the probes with a bar each. 1080p layout, scaled with the screen.
/// </summary>
internal sealed class HealthMetricsPanelView
{
    internal enum Mode { Hidden, Clear, Solid }

    static readonly Color PANEL = new( 10 / 255f, 12 / 255f, 18 / 255f, .92f );
    // see-through: the cars show behind it; the text keeps a dark outline to stay readable
    const float CLEAR_PANEL_ALPHA = .35f;
    const float CLEAR_FILL_SCALE = .6f;
    static readonly Color SHADOW = new( 0, 0, 0, .85f );
    static readonly Color ROW = new( 1, 1, 1, .04f );
    static readonly Color LINE = new( 1, 1, 1, .08f );
    static readonly Color TEXT = new( 240 / 255f, 240 / 255f, 236 / 255f );
    static readonly Color MUTED = new( 150 / 255f, 154 / 255f, 166 / 255f );
    static readonly Color ACCENT = new( 225 / 255f, 30 / 255f, 40 / 255f );
    static readonly Color GOLD = new( 240 / 255f, 196 / 255f, 60 / 255f );
    static readonly Color UP = new( 70 / 255f, 210 / 255f, 110 / 255f );
    static readonly Color DOWN = new( 235 / 255f, 75 / 255f, 75 / 255f );

    const float BUDGET_60 = 1000f / 60;
    const float BUDGET_30 = 1000f / 30;
    const float GRAPH_MAX_MS = 50;
    const float WIDTH = 540;
    const float PAD = 16;
    const float ROW_HEIGHT = 22;
    const int MAX_ROWS = 16;
    const int IDLE_FRAMES = 120;

    Mode mode;
    GUIStyle label;

    /// <summary>Draws the panel at the top left of the current GUI space, scaled for a screen of that height.</summary>
    internal void Draw( HealthMetricsSnapshot data, Mode mode, bool details, float screenHeight )
    {
        this.mode = mode;
        var rows = data.rows;
        label ??= new GUIStyle( GUI.skin.label ) { richText = false, wordWrap = false, clipping = TextClipping.Clip, padding = new RectOffset() };

        var scale = Mathf.Clamp( screenHeight / 1080f, .7f, 2f );
        var matrix = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale( new Vector3( scale, scale, 1 ) );

        var height = PAD + 26 + 64 + 104 + 24 + rows.Count * ROW_HEIGHT + 34 + PAD;
        var panel = new Rect( 20, 20, WIDTH, height );
        var panelColor = PANEL;
        if( mode == Mode.Clear ) panelColor.a = CLEAR_PANEL_ALPHA;
        Fill( panel, panelColor, 10, kept: true );
        Fill( new Rect( panel.x, panel.y + 10, 3, panel.height - 20 ), ACCENT, 1.5f, kept: true );

        var x = panel.x + PAD;
        var w = panel.width - PAD * 2;
        var y = panel.y + PAD;

        // header: the panel's name, the build it runs in
        Text( new Rect( x, y, w, 22 ), "HEALTH METRICS", GOLD, 15, FontStyle.Bold );
        Text( new Rect( x, y + 2, w, 22 ), data.label, MUTED, 12, FontStyle.Normal, TextAnchor.UpperRight );
        y += 26;
        Fill( new Rect( x, y, w, 1 ), LINE );
        y += 10;

        // stats: FPS large, then frame time, memory, hitches
        var fpsColor = data.avgMs <= BUDGET_60 + .5f ? UP : data.avgMs <= BUDGET_30 ? GOLD : DOWN;
        Text( new Rect( x, y - 4, 96, 40 ), Mathf.RoundToInt( data.fps ).ToString(), fpsColor, 34, FontStyle.Bold );
        Text( new Rect( x, y + 36, 96, 14 ), "FPS", MUTED, 10, FontStyle.Bold );
        var column = ( w - 104 ) / 3;
        var cx = x + 104;
        Stat( new Rect( cx, y, column, 50 ), "FRAME", $"{data.avgMs:F1} ms", $"peak {data.peakMs:F1} ms", Grade( data.peakMs ) );
        Stat( new Rect( cx + column, y, column, 50 ), "MEMORY", Bytes( data.used ), $"mono {Bytes( data.mono )} · of {Bytes( data.reserved )}", TEXT );
        var hitches = data.hitches;
        Stat( new Rect( cx + column * 2, y, column, 50 ), "HITCHES", hitches.ToString(), $"worst {data.worstMs:F0} ms", hitches > 0 ? GOLD : TEXT );
        y += 64;

        // the last frames against the 60 and 30 FPS budgets
        var graph = new Rect( x, y, w, 90 );
        Fill( graph, ROW, 4 );
        Budget( graph, BUDGET_60, "60" );
        Budget( graph, BUDGET_30, "30" );
        var bar = graph.width / data.history.Length;
        for( int i = 0; i < data.history.Length; i++ )
        {
            var ms = data.history[( data.cursor + i ) % data.history.Length];
            if( ms <= 0 ) continue;
            var h = Mathf.Min( 1, ms / GRAPH_MAX_MS ) * graph.height;
            var color = Grade( ms );
            color.a = .85f;
            Fill( new Rect( graph.x + i * bar, graph.yMax - h, Mathf.Max( 1, bar - .5f ), h ), color );
        }
        y += 104;

        // the probes, heaviest first
        Text( new Rect( x, y, w, 16 ), "SYSTEM", MUTED, 10, FontStyle.Bold );
        Text( new Rect( x + w - 200, y, 60, 16 ), "AVG", MUTED, 10, FontStyle.Bold, TextAnchor.UpperRight );
        Text( new Rect( x + w - 132, y, 60, 16 ), "PEAK", MUTED, 10, FontStyle.Bold, TextAnchor.UpperRight );
        Text( new Rect( x + w - 60, y, 60, 16 ), "CALLS", MUTED, 10, FontStyle.Bold, TextAnchor.UpperRight );
        y += 20;
        var heaviest = 0.0;
        foreach( var probe in rows ) if( !probe.part && probe.ms > heaviest ) heaviest = probe.ms;
        for( int i = 0; i < rows.Count; i++ )
        {
            var probe = rows[i];
            var row = new Rect( x, y, w, ROW_HEIGHT - 2 );
            if( i % 2 == 0 ) Fill( row, ROW, 3 );
            var indent = probe.part ? 16 : 0;
            var nameWidth = w - 210 - indent;
            // the bar under the name: its share of the heaviest probe, colored by its share of a 60 FPS frame
            var share = heaviest > 0 ? (float)( probe.ms / heaviest ) : 0;
            var barColor = Load( probe.ms );
            barColor.a = probe.idle ? .15f : .35f;
            Fill( new Rect( row.x + 6 + indent, row.y + 3, Mathf.Max( 2, ( nameWidth - 12 ) * share ), row.height - 6 ), barColor, 2 );
            var nameColor = probe.idle || probe.part ? MUTED : TEXT;
            Text( new Rect( row.x + 10 + indent, row.y + 3, nameWidth, row.height ), probe.name, nameColor, 12, FontStyle.Normal );
            Text( new Rect( x + w - 200, row.y + 3, 60, row.height ), Ms( probe.ms ), probe.idle ? MUTED : Load( probe.ms ), 12, FontStyle.Bold, TextAnchor.UpperRight );
            Text( new Rect( x + w - 132, row.y + 3, 60, row.height ), Ms( probe.peak ), MUTED, 12, FontStyle.Normal, TextAnchor.UpperRight );
            Text( new Rect( x + w - 60, row.y + 3, 56, row.height ), probe.idle ? "–" : probe.calls.ToString(), MUTED, 12, FontStyle.Normal, TextAnchor.UpperRight );
            y += ROW_HEIGHT;
        }

        // keys
        y += 10;
        var keyX = Key( x, y, "F3" );
        keyX = Hint( keyX, y, mode == Mode.Clear ? "solid" : "hide" );
        keyX = Key( keyX + 12, y, "F4" );
        Hint( keyX, y, details ? "hide parts" : "show parts" );
        Text( new Rect( x, y + 2, w, 18 ), "ms per frame, averaged", MUTED, 11, FontStyle.Italic, TextAnchor.UpperRight );

        GUI.matrix = matrix;
    }

    void Stat( Rect at, string title, string value, string note, Color color )
    {
        Text( new Rect( at.x, at.y, at.width, 14 ), title, MUTED, 10, FontStyle.Bold );
        Text( new Rect( at.x, at.y + 13, at.width, 22 ), value, color, 17, FontStyle.Bold );
        Text( new Rect( at.x, at.y + 36, at.width, 14 ), note, MUTED, 10, FontStyle.Normal );
    }

    void Budget( Rect graph, float ms, string fpsLabel )
    {
        var y = graph.yMax - ms / GRAPH_MAX_MS * graph.height;
        Fill( new Rect( graph.x, y, graph.width, 1 ), new Color( 1, 1, 1, .18f ) );
        Text( new Rect( graph.xMax - 50, y - 13, 46, 12 ), $"{fpsLabel} FPS", MUTED, 9, FontStyle.Bold, TextAnchor.UpperRight );
    }

    float Key( float x, float y, string key )
    {
        var r = new Rect( x, y, 26, 18 );
        Fill( r, LINE, 4 );
        Fill( new Rect( r.x, r.yMax - 2, r.width, 2 ), new Color( 1, 1, 1, .12f ), 1 );
        Text( new Rect( r.x, r.y + 2, r.width, 16 ), key, TEXT, 10, FontStyle.Bold, TextAnchor.UpperCenter );
        return r.xMax + 6;
    }

    float Hint( float x, float y, string text )
    {
        Text( new Rect( x, y + 2, 120, 18 ), text, MUTED, 11, FontStyle.Normal );
        return x + label.CalcSize( new GUIContent( text ) ).x;
    }

    void Text( Rect at, string text, Color color, int size, FontStyle style, TextAnchor anchor = TextAnchor.UpperLeft )
    {
        label.fontSize = size;
        label.fontStyle = style;
        label.alignment = anchor;
        if( mode == Mode.Clear )
        {
            // a dark outline: readable over the track once the panel lets it through
            label.normal.textColor = SHADOW;
            for( int dx = -1; dx <= 1; dx++ )
                for( int dy = -1; dy <= 1; dy++ )
                    if( dx != 0 || dy != 0 ) GUI.Label( new Rect( at.x + dx, at.y + dy, at.width, at.height ), text, label );
        }
        label.normal.textColor = color;
        GUI.Label( at, text, label );
    }

    // see-through, the rows, bars and graph fade with the panel (kept: the panel and its stripe, already set)
    void Fill( Rect at, Color color, float radius = 0, bool kept = false )
    {
        if( mode == Mode.Clear && !kept ) color.a *= CLEAR_FILL_SCALE;
        GUI.DrawTexture( at, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, color, 0, radius );
    }

    // a frame: green inside 60 FPS, gold inside 30, red beyond
    static Color Grade( float ms ) => ms <= BUDGET_60 + .5f ? UP : ms <= BUDGET_30 ? GOLD : DOWN;

    // one system's share of a 60 FPS frame: green under 3%, gold under 12%, red above
    static Color Load( double ms ) => ms < .5 ? UP : ms < 2 ? GOLD : DOWN;

    static string Ms( double ms ) => ms >= 10 ? ms.ToString( "F1" ) : ms >= 1 ? ms.ToString( "F2" ) : ms.ToString( "F3" );

    static string Bytes( long bytes )
    {
        const double MB = 1024 * 1024;
        return bytes >= 1024 * MB ? $"{bytes / ( 1024 * MB ):F2} GB" : $"{bytes / MB:F0} MB";
    }
}
#endif
