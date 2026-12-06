// Owner: agent K. Toasts (K5): app-wide queue rendered by Kit.Root in the bottom-right corner; auto-dismiss on the app's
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

    /// <summary>Default time a toast stays visible.</summary>
    public static TimeSpan DefaultDuration { get; set; } = TimeSpan.FromSeconds(4);

    /// <summary>Shows a toast in every window with a Kit.Root; returns its id. duration null = <see cref="DefaultDuration"/>; TimeSpan.Zero = until closed.</summary>
    public static long ShowToast(this App cx, string title, string? description = null, ToastVariant variant = ToastVariant.Default, TimeSpan? duration = null)
    {
        var q = cx.GlobalOrDefault(() => new ToastQueue());
        var item = new ToastItem(++q.Next, title, description, variant);
        q.Items.Add(item);
        cx.Refresh();
        var d = duration ?? DefaultDuration;
        if (d > TimeSpan.Zero)
            cx.Spawn(async app =>
            {
                await app.BackgroundExecutor.Timer(d);
                app.DismissToast(item.Id);
            });
        return item.Id;
    }

    /// <summary>Removes a toast.</summary>
    public static void DismissToast(this App cx, long id)
    {
        if (cx.TryGlobal<ToastQueue>() is not { } q) return;
        if (q.Items.RemoveAll(i => i.Id == id) > 0) cx.Refresh();
    }

    /// <summary>The toasts currently shown (oldest first).</summary>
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
