using Gpx;
using Gpx.Components;

namespace ShowcaseExample;

// Actions (GPUI: actions!(showcase, [...])). Bound in Program.cs; handled by the views.
public sealed record Increment : IAction;
public sealed record Decrement : IAction;
public sealed record ResetClicks : IAction;
public sealed record ToggleDark : IAction;
public sealed record ToggleZebra : IAction;
public sealed record FocusNote : IAction;
public sealed record FocusList : IAction;
public sealed record SelectNext : IAction;
public sealed record SelectPrev : IAction;
public sealed record SelectFirst : IAction;
public sealed record SelectLast : IAction;
public sealed record PageDown : IAction;
public sealed record PageUp : IAction;

/// <summary>What changed (subscribers use it for the activity log).</summary>
public sealed record StateEvent(string What);

/// <summary>
/// The one shared model of the demo. Controls, keyboard shortcuts and list clicks all mutate it through these methods;
/// the controls panel, the list and the inspector each observe it and render their own view of it.
/// </summary>
public sealed class ShowcaseState : IEventEmitter<StateEvent>
{
    public const int RowCount = 10_000;

    public int Clicks { get; private set; }
    public bool Dark { get; private set; }
    public bool Zebra { get; private set; } = true;
    public bool ShowUnicode { get; private set; } = true;
    public string Note { get; private set; } = "";
    public int SelectedRow { get; private set; }
    public long Revision { get; private set; }

    public void AddClicks(int delta, Context<ShowcaseState> cx) { Clicks += delta; Changed($"clicks {(delta >= 0 ? "+" : "")}{delta} → {Clicks}", cx); }
    public void ResetClicks(Context<ShowcaseState> cx) { Clicks = 0; Changed("clicks reset", cx); }
    public void SetDark(bool dark, Context<ShowcaseState> cx) { if (Dark == dark) return; Dark = dark; Changed(dark ? "dark theme" : "light theme", cx); }
    public void SetZebra(bool on, Context<ShowcaseState> cx) { if (Zebra == on) return; Zebra = on; Changed($"zebra rows {(on ? "on" : "off")}", cx); }
    public void SetShowUnicode(bool on, Context<ShowcaseState> cx) { if (ShowUnicode == on) return; ShowUnicode = on; Changed($"unicode panel {(on ? "shown" : "hidden")}", cx); }
    public void SetNote(string note, Context<ShowcaseState> cx) { if (Note == note) return; Note = note; Changed($"note: {Truncate(note)}", cx); }
    public void Select(int row, Context<ShowcaseState> cx)
    {
        row = Math.Clamp(row, 0, RowCount - 1);
        if (row == SelectedRow) return;
        SelectedRow = row;
        Changed($"row {row} selected", cx);
    }

    void Changed(string what, Context<ShowcaseState> cx)
    {
        Revision++;
        cx.Notify();
        cx.Emit<ShowcaseState, StateEvent>(new StateEvent(what));
    }

    static string Truncate(string s) => s.Length <= 24 ? $"“{s}”" : $"“{s[..24]}…”";
}

/// <summary>Light and dark palettes; views pick one from ShowcaseState.Dark.</summary>
public sealed record Palette(Rgba Background, Rgba Panel, Rgba PanelBorder, Rgba Text, Rgba Muted, Rgba Accent,
    Rgba RowEven, Rgba RowOdd, Rgba RowHover, Rgba RowActive, Rgba RowSelected, Rgba Header)
{
    /// <summary>Colors for the Gpx.Components controls (Button, Checkbox, Switch) in this palette.</summary>
    public ControlTheme Controls => this == Dark ? DarkControls : LightControls;

    static readonly ControlTheme LightControls = new(
        Accent: Colors.Rgb(0x1e66f5), AccentHover: Colors.Rgb(0x1a5ad8), AccentActive: Colors.Rgb(0x164fbf),
        Surface: Colors.Rgb(0xffffff), SurfaceHover: Colors.Rgb(0xe6e9ef), SurfaceActive: Colors.Rgb(0xdce0e8),
        Border: Colors.Rgb(0xccd0da), Text: Colors.Rgb(0x4c4f69), TextOnAccent: Colors.Rgb(0xffffff), FocusRing: Colors.Rgb(0x7287fd));
    static readonly ControlTheme DarkControls = new(
        Accent: Colors.Rgb(0x89b4fa), AccentHover: Colors.Rgb(0x9fc2fb), AccentActive: Colors.Rgb(0xb4d0fc),
        Surface: Colors.Rgb(0x313244), SurfaceHover: Colors.Rgb(0x45475a), SurfaceActive: Colors.Rgb(0x585b70),
        Border: Colors.Rgb(0x45475a), Text: Colors.Rgb(0xcdd6f4), TextOnAccent: Colors.Rgb(0x11111b), FocusRing: Colors.Rgb(0xb4befe));

    public static readonly Palette Light = new(
        Background: Colors.Rgb(0xeff1f5), Panel: Colors.Rgb(0xffffff), PanelBorder: Colors.Rgb(0xccd0da), Text: Colors.Rgb(0x4c4f69),
        Muted: Colors.Rgb(0x8c8fa1), Accent: Colors.Rgb(0x1e66f5), RowEven: Colors.Rgb(0xffffff), RowOdd: Colors.Rgb(0xf4f5f8),
        RowHover: Colors.Rgb(0xdce0e8), RowActive: Colors.Rgb(0xbcc0cc), RowSelected: Colors.Rgb(0xc9d9fb), Header: Colors.Rgb(0xe6e9ef));
    public static readonly Palette Dark = new(
        Background: Colors.Rgb(0x11111b), Panel: Colors.Rgb(0x1e1e2e), PanelBorder: Colors.Rgb(0x313244), Text: Colors.Rgb(0xcdd6f4),
        Muted: Colors.Rgb(0x7f849c), Accent: Colors.Rgb(0x89b4fa), RowEven: Colors.Rgb(0x1e1e2e), RowOdd: Colors.Rgb(0x232334),
        RowHover: Colors.Rgb(0x313244), RowActive: Colors.Rgb(0x45475a), RowSelected: Colors.Rgb(0x2c3d63), Header: Colors.Rgb(0x181825));
    public static Palette For(ShowcaseState s) => s.Dark ? Dark : Light;
}
