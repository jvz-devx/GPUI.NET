// Toasts: app-wide queue rendered by Kit.Root in the bottom-right corner; auto-dismiss on the app's
// timer (virtual time on the headless platform), close button, newest on top.
using Gpx.ComponentKit.Base;

namespace Gpx.ComponentKit;

/// <summary>Toast style.</summary>
public enum ToastVariant
{
    /// <summary>Neutral.</summary>
    Default,
    /// <summary>Success.</summary>
    Success,
    /// <summary>Error/destructive.</summary>
    Destructive,
}

/// <summary>One visible toast.</summary>
/// <param name="Id">Unique id.</param>
/// <param name="Title">Title.</param>
/// <param name="Description">Optional detail line.</param>
/// <param name="Variant">Style.</param>
public sealed record ToastItem(long Id, string Title, string? Description, ToastVariant Variant);

/// <summary>Showing toasts: <c>cx.ShowToast("Saved", "All changes are stored.")</c>. Requires Kit.Root in the window.</summary>
public static class Toaster
{
    sealed class ToastQueue { public readonly List<ToastItem> Items = []; public long Next; }

    static readonly TimeSpan s_defaultDuration = TimeSpan.FromSeconds(4);

    /// <summary>Shows a toast in every window with a Kit.Root; returns its id. duration null = 4 seconds; TimeSpan.Zero = until closed.</summary>
    /// <param name="cx">The app.</param>
    /// <param name="title">The toast title, also its accessible name.</param>
    /// <param name="description">An optional detail line, or null for none.</param>
    /// <param name="variant">The style; <see cref="ToastVariant.Destructive"/> is announced like an alert.</param>
    /// <param name="duration">How long the toast stays, measured on the app's timer; null means 4 seconds, and
    /// <see cref="TimeSpan.Zero"/> or a negative value keeps it until closed.</param>
    /// <returns>The toast's id for <see cref="DismissToast"/>, unique within the app.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public static long ShowToast(this App cx, string title, string? description = null, ToastVariant variant = ToastVariant.Default, TimeSpan? duration = null)
    {
        var q = cx.GlobalOrDefault(() => new ToastQueue());
        var item = new ToastItem(++q.Next, title, description, variant);
        q.Items.Add(item);
        cx.RefreshWindows();
        var d = duration ?? s_defaultDuration;
        if (d > TimeSpan.Zero)
            cx.Spawn(async app =>
            {
                await app.BackgroundExecutor.Timer(d);
                app.DismissToast(item.Id);
            });
        return item.Id;
    }

    /// <summary>Removes a toast.</summary>
    /// <param name="cx">The app.</param>
    /// <param name="id">The id <see cref="ShowToast"/> returned. An unknown or already dismissed id does nothing.</param>
    /// <exception cref="InvalidOperationException">Called off the UI thread while the toast is shown (removing it refreshes
    /// the windows).</exception>
    public static void DismissToast(this App cx, long id)
    {
        if (cx.TryGlobal<ToastQueue>() is not { } q) return;
        if (q.Items.RemoveAll(i => i.Id == id) > 0) cx.RefreshWindows();
    }

    /// <summary>The toasts currently shown (oldest first).</summary>
    /// <param name="cx">The app.</param>
    /// <returns>The live queue, not a copy: it changes as toasts are shown and dismissed, so copy it before showing or
    /// dismissing toasts while you iterate. Empty when no toast was ever shown.</returns>
    public static IReadOnlyList<ToastItem> Toasts(this App cx) => cx.TryGlobal<ToastQueue>()?.Items ?? (IReadOnlyList<ToastItem>)[];

    internal static void RequestOverlay(Window window, App cx)
    {
        if (cx.TryGlobal<ToastQueue>() is not { Items.Count: > 0 } q) return;
        var items = q.Items.ToArray();
        var vp = window.ViewportSize;
        Overlays.Request(window, new OverlayRequest
        {
            Key = "kit-toasts",
            AnchorBounds = new Bounds(vp.Width - 8, vp.Height - 8, 0, 0),
            Side = OverlaySide.Top,
            Align = OverlayAlign.End,
            Gap = 0,
            Build = (w, app) =>
            {
                var t = app.KitTheme();
                var col = Ui.Div().Id("kit-toasts").Role(AccessibilityRole.Group).AriaLabel("Notifications").Flex().FlexCol().Gap(Length.Rems(0.5f)).W(Length.Rems(22));
                for (int i = items.Length - 1; i >= 0; i--)
                {
                    var it = items[i];
                    var accent = it.Variant switch { ToastVariant.Success => t.Colors.Success, ToastVariant.Destructive => t.Colors.Destructive, _ => t.Colors.Border };
                    var text = Ui.Div().Flex().FlexCol().Flex1().Gap(Length.Rems(0.125f))
                        .Child(Ui.Div().FontWeight(t.Typography.Semibold).Child(it.Title));
                    if (it.Description is not null) text.Child(KitStyle.Muted(Ui.Div(), t).Child(it.Description));
                    var id = it.Id;
                    var card = KitStyle.PopoverSurface(Ui.Div(), t).Id(("kit-toast", (int)id)).Occlude()
                        // Errors are announced like an alert; other toasts are a labelled group (title = name, description = detail).
                        .Role(it.Variant == ToastVariant.Destructive ? AccessibilityRole.AlertDialog : AccessibilityRole.Group).AriaLabel(it.Title)
                        .Flex().FlexRow().ItemsStart().Gap(Length.Rems(0.75f)).P(Length.Rems(0.875f)).BorderColor(accent)
                        .Child(text)
                        .Child(Kit.Button("×").Id(("kit-toast-close", (int)id)).Ghost().Small().AriaLabel("Dismiss notification").OnClick((_, _, a) => a.DismissToast(id)));
                    if (it.Description is not null) card.AriaDescription(it.Description);
                    col.Child(card);
                }
                return col;
            },
        });
    }
}
