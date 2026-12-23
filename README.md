# 📊 Unity Health Metrics

How your game runs on a player's machine: an in-game panel and a text report, in builds you choose. Every other build carries none of it.

[![Download the latest release](https://img.shields.io/github/v/release/k10czar/UnityHealthMetrics?style=for-the-badge&label=%E2%AC%87%20Download&color=2ea44f)](https://github.com/k10czar/UnityHealthMetrics/releases/latest)

<a href="Documentation~/health-metrics-panel.png"><img src="Documentation~/health-metrics-panel.png" align="right" width="360" alt="The Health Metrics panel over a made-up game: FPS, frame time, memory, hitches, a graph of the last frames and the cost of each system"></a>

## What it does

- **Panel.** `F3` shows and hides it; `F4` shows the parts of each probe while it shows. On a pad, `L3` + `R3` cycles hidden → panel → panel with its parts → hidden. Each input works either way: one button that cycles, or a show / hide button plus a parts button (keys and chords can be changed). How much of the game shows through the panel is a project setting, not a key. The hints at the bottom name the keys or the pad buttons, whichever was used last. FPS, frame time, CPU main thread, CPU render thread and GPU time (the average and the peak of the last seconds, graded against the same budgets), memory, hitches, the last 240 frames against the target and minimum FPS budgets (60 and 30 by default), and each system's cost (average per frame and peak, over the same last seconds it ran), heaviest first; a system that stopped running is dimmed at the end of the list.
- **Probes.** One per system, around its per-frame work. Every instance adds into the same probe, and a probe can be a part of another.
- **Events.** One-off timings such as loads and saves.
- **Report.** When the game closes, `health-metrics_<date>.txt` is written beside `Player.log`: the build, the machine, frame times, the hitches with their scene, GC and GPU time, the session's average and worst CPU and GPU time, every probe and every event. Ask a tester for that file.
- **Stutter log.** A frame much longer than the ones around it (1.5 times the usual and 4 ms over it, by default) is a stutter, even far below the hitch limit. Each one is a row of `stutters_<date>.csv`, beside the report and written while playing: the frame's CPU main, render thread and GPU times next to the usual ones, the time spent in each phase of Unity's loop, the probes and counters of that frame and the two before it, garbage collections, draw calls and console logs. The report sums them up: whose time it was, whether they come at a steady rhythm, and which systems ran in the stutters more often than in the other frames.
- **Costs nothing when off.** Without the `HEALTH_METRICS` define the calls are removed by the compiler, arguments included.

<br clear="right">

## Requirements

- Unity 6 or newer.
- No dependency. The keys and pad chords are read through the Input System when the project has it on (package installed and in **Active Input Handling**), else through the old input manager. With both on, the settings choose one.
- CPU and GPU frame times come from Unity's `FrameTimingManager`. The editor and development builds always have it; a release player needs **Player Settings → Other → Frame Timing Stats** on, else the panel shows `n/a`. In the Editor, a build with `HEALTH_METRICS` turns it on for the length of that build and restores your setting afterwards (`HealthMetricsBuildSettings`), so only the builds that measure pay for it. GPU time arrives a few frames late and some platforms or graphics APIs do not report it (the panel shows `–` until a reading comes). Matching a GPU time to a slow frame in the report needs Windows.

## Install

In Unity, **Window → Package Manager → + → Install package from git URL**:

```
https://github.com/k10czar/UnityHealthMetrics.git#v1.1.0
```

Or add it to your project's `Assets/`, for example as a git submodule (use one of the two, not both):

```
git submodule add https://github.com/k10czar/UnityHealthMetrics.git Assets/Plugins/K10/HealthMetrics
```

Then add `HEALTH_METRICS` to the scripting defines of the build profile you want to measure. The settings page (below) says whether the active profile has it, and adds or removes it with one button.

## Use

```csharp
static readonly HealthMetrics.Probe UPDATE = new( "Enemies.Update" );
static readonly HealthMetrics.Probe PATHS = new( "Enemies.Pathfinding", UPDATE );   // a part of it

void Update()
{
    UPDATE.Begin();
    // ...
    UPDATE.End();
}
```

```csharp
HealthMetrics.Event( "Level.Load" );
// ...
HealthMetrics.EventEnd( "Level.Load" );

HealthMetrics.Record( "Save.Upload", milliseconds );            // something else timed it
static readonly HealthMetrics.Counter SENT = new( "Net.Sent" );
SENT.Add();                                                     // counted per frame, for the stutter log
HealthMetrics.SetContext( () => hosting ? "host" : "solo" );    // what the game was doing, groups the stutters
HealthMetrics.SetLabel( () => "1.4.2 internal" );               // what names the build
```

## Settings

**Project Settings → K10 → 📊 Health Metrics**, with a live preview of the panel over a TV test card, beside the fields (stacked above them on a narrow window):

| Group | What you can change | Default |
|---|---|---|
| Appearance | Background, opacity (how much the panel hides the game), scale, title, accent, text and muted colors, good / warning / bad colors | the picture above |
| Budgets | Target and minimum FPS, what counts as a hitch, what counts as a stutter, per-system warning and bad costs | 60 and 30 FPS, 50 ms, 1.5 times and 4 ms, 0.5 and 2 ms |
| Keys | The panel's key, and a parts key if you add one (without it, the panel's key cycles) | `F3`, `F4` |
| Pad | The panel's chord, and a parts chord if you add one (without it, the panel's chord cycles), up to three buttons each, for the Input System and for the old input manager (joystick button numbers, which change with the platform). Both are shown; the one the project does not read is grayed out, and with both inputs on, **Read from** picks one | `L3` + `R3`, cycling |

They are saved to `ProjectSettings/HealthMetrics.json`: commit it to share them. Builds with `HEALTH_METRICS` copy it into StreamingAssets, so no asset is added to your project. On Android and Web the panel shows the defaults until the file has loaded.

## Works with

Neither is required. Each integration turns on only when both tools are in the project.

- **[Unity Shipyard](https://github.com/k10czar/UnityShipyard)**: the panel and the report name the build with the code Shipyard stamped. In the Shipyard window, a build with `HEALTH_METRICS` is tagged and badged `metrics`, and uploading it asks first.
- **[K10](https://github.com/k10czar/K10)**: with `HEALTH_METRICS` and `CODE_METRICS` both defined, K10's own measures (job completion, visibility checks, asset loads) show up as `K10.*` probes and events. `CODE_METRICS` also turns on K10's own logs and on-screen notifications.

## Screenshot

The picture above shows made-up systems and numbers. Nothing in it comes from a real project or computer. After changing the panel, take it again with **K10 → 📊 Health Metrics → 📸 README screenshot**. Unity ignores folders ending in `~`, so the picture is not imported into projects.

## License

[MIT](LICENSE)
