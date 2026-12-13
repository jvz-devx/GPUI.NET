using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Gpx.ComponentKit;
using Gpx.Styling;

namespace Gpx.Previewing;

// Reflection belongs to this JIT-only tool, never to the app or the framework.
sealed record PreviewItem(MethodInfo Method, PreviewAttribute Options)
{
    internal string Label => Options.Name ?? Method.Name;
    internal string Id => $"{Method.DeclaringType!.FullName}.{Method.Name}";

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Debug app assemblies in the untrimmed preview host.")]
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Debug app assemblies in the untrimmed preview host.")]
    internal static PreviewItem[] Discover(Assembly assembly) =>
        (from type in assembly.GetTypes()
         from method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static |
                                        BindingFlags.Instance | BindingFlags.DeclaredOnly)
         let options = method.GetCustomAttribute<PreviewAttribute>(false)
         where options != null
         select new PreviewItem(method, options))
        .OrderBy(item => item.Id, StringComparer.Ordinal).ThenBy(item => item.Options.Line).ToArray();

    /// <summary>Window bounds for a preview process. Each preview the editor starts gets the next slot
    /// (GPX_PREVIEW_SLOT), so its window cascades instead of covering the previous one.</summary>
    internal static Bounds WindowBounds(string? slot)
    {
        int step = int.TryParse(slot, out int n) && n > 0 ? n % 8 : 0;
        float origin = 80 + 32 * step;
        return new Bounds(origin, origin, 960, 640);
    }

    internal static PreviewItem? Select(PreviewItem[] items, string? target, int line = 0)
    {
        if (string.IsNullOrEmpty(target)) return items.FirstOrDefault();
        if (!target.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            return items.FirstOrDefault(i => i.Id == target || i.Method.DeclaringType!.FullName == target ||
                i.Method.DeclaringType.Name == target || i.Method.Name == target);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return items.Where(i => (Path.GetFileName(target) == target ? Path.GetFileName(i.Options.File) : i.Options.File)
                .Equals(target, comparison) && (line == 0 || i.Options.Line <= line))
            .OrderBy(i => line == 0 ? i.Options.Line : -i.Options.Line).FirstOrDefault();
    }

    internal IIntoElement Build(Window window, App app)
    {
        var parameters = Method.GetParameters();
        if (!Method.IsStatic || Method.ContainsGenericParameters || !typeof(IIntoElement).IsAssignableFrom(Method.ReturnType) ||
            !(parameters.Length == 0 || parameters.Length == 2 && parameters[0].ParameterType == typeof(Window)
                && parameters[1].ParameterType == typeof(App)))
            throw new InvalidOperationException($"{Id} must be static, return IIntoElement and take () or (Window, App).");
        return (IIntoElement?)Method.Invoke(null, parameters.Length == 0 ? null : [window, app])
            ?? throw new InvalidOperationException($"{Id} returned null.");
    }
}

sealed class PreviewView(PreviewItem[] items, string? target, int line = 0) : IRender<PreviewView>
{
    PreviewItem[] _items = items;
    PreviewItem? _current = PreviewItem.Select(items, target, line);
    int _size;
    public string? Selected => _current?.Id;
    public string? Diagnostic { get; set; }
    public void ApplyTheme(App app) => app.SetKitAppearance(_current?.Options.Theme ?? ThemeAppearance.Light);

    public void Reload(PreviewItem[] updated, App app)
    {
        _items = updated;
        var old = _current;
        _current = updated.FirstOrDefault(i => i.Id == old?.Id) ?? PreviewItem.Select(updated, target, line);
        if (old?.Options.Theme != _current?.Options.Theme) ApplyTheme(app);
        Diagnostic = null;
        app.RefreshWindows();
    }

    public IIntoElement Render(Window window, Context<PreviewView> cx)
    {
        var colors = cx.KitTheme().Colors;
        var list = Ui.Div().Id("picker").W(Length.Px(184)).FlexShrink0().Flex().FlexCol().Gap(6).P(10)
            .OverflowYScroll().BorderR(1).BorderColor(colors.Border)
            .Child(Ui.Div().TextSm().FontWeight(FontWeight.Semibold).Child("Previews"));
        foreach (var item in _items)
        {
            var button = Kit.Button(item.Label).Id(item.Id).FullWidth().OnClick(cx.Listener<ClickEvent>((self, _, _, c) =>
            {
                self._current = item;
                self._size = 0;
                self.ApplyTheme(c);
                c.Notify();
            }));
            list.Child(item == _current ? button.Primary() : button.Ghost());
        }

        var pane = Ui.Div().Flex1().MinW(Length.Px(0)).Flex().FlexCol();
        if (Diagnostic != null) pane.Child(Error(Diagnostic, cx));
        if (_current is { } current)
        {
            var theme = cx.Theme().Appearance;
            var (width, height) = _size switch
            {
                1 => (320, 480), 2 => (768, 512),
                _ => (current.Options.Width, current.Options.Height)
            };
            pane.Child(Ui.Div().Flex().FlexRow().Gap(8).ItemsCenter().P(10)
                .Child(Kit.Button(theme.ToString()).Id("theme").Outline()
                    .OnClick((_, _, app) => app.SetKitAppearance(theme == ThemeAppearance.Dark ? ThemeAppearance.Light : ThemeAppearance.Dark)))
                .Child(Kit.Button($"{width} × {height}").Id("size").Outline()
                    .OnClick(cx.Listener<ClickEvent>((self, _, _, c) => { self._size = (self._size + 1) % 3; c.Notify(); })))
                .Child(Ui.Div().TextXs().TextColor(colors.MutedForeground).Child($"{current.Method.DeclaringType!.Name}.{current.Method.Name}")));
            pane.Child(Ui.Div().Id("canvas").Flex1().MinH(Length.Px(0)).OverflowScroll().Bg(colors.Muted).P(16)
                .Child(Ui.Div().W(Length.Px(Math.Max(1, width))).H(Length.Px(Math.Max(1, height))).FlexShrink0()
                    .OverflowHidden().Bg(colors.Background).Child(new Sample(current))));
        }
        else if (Diagnostic == null)
            pane.Child(Ui.Div().P(16).Child(target == null ? "No [Preview] methods found." : $"No preview matches {target}."));
        return Kit.Root(Ui.Div().SizeFull().Flex().FlexRow().Child(list).Child(pane));
    }

    static Div Error(string message, App app) => Ui.Div().Id("error").Role(AccessibilityRole.AlertDialog)
        .AriaLabel(message).TextColor(app.KitTheme().Colors.Destructive).P(12).Child(message);

    // Gpx defers rendering child views until layout. Catch both factory and child Render failures here.
    sealed class Sample(PreviewItem item) : Element<AnyElement, bool>
    {
        public override ElementId? ElementId => item.Id;

        public override (LayoutId, AnyElement) RequestLayout(GlobalElementId? id, Window window, App cx)
        {
            try
            {
                var child = item.Build(window, cx).IntoElement();
                return (child.RequestLayout(window, cx), child);
            }
            catch (Exception ex)
            {
                var error = Error(ex.GetBaseException().Message, cx).IntoElement();
                return (error.RequestLayout(window, cx), error);
            }
        }

        public override bool Prepaint(GlobalElementId? id, Bounds bounds, ref AnyElement child, Window window, App cx)
        {
            child.Prepaint(window, cx);
            return true;
        }

        public override void Paint(GlobalElementId? id, Bounds bounds, ref AnyElement child, ref bool state, Window window, App cx)
            => child.Paint(window, cx);
    }
}
