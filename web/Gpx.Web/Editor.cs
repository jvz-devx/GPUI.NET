using Gpx;
using Gpx.ComponentKit;
using Gpx.Components;

sealed class Editor : IRender<Editor>
{
    readonly Entity<TextInput> _message;
    readonly ScrollHandle _scroll = new();
    bool _preview = true;

    Editor(Window window, Context<Editor> app)
    {
        _message = TextInput.NewMultiLine(app, placeholder: "Type a message");
        app.Observe(_message, (_, _, cx) => cx.Notify());
        _message.Read(app).FocusHandle.Focus(window);
    }

    internal static void Open(App app) => app.OpenWindow(new WindowOptions { Title = "Gpx Text" },
        (window, cx) => cx.New<Editor>(c => new Editor(window, c)));

    public IIntoElement Render(Window window, Context<Editor> cx)
    {
        var content = Ui.Div().Id("editor").SizeFull().OverflowYScroll().TrackScroll(_scroll)
            .Child(Ui.Div().Flex().FlexCol().P4().Gap4()
                .Child(Kit.TextArea(_message).AriaLabel("Message").Height(Length.Rems(6)))
                .Child(Kit.Checkbox("show", _preview).Label("Show preview")
                    .OnChange((show, w, _) => { _preview = show; w.Refresh(); }))
                .Child(Kit.Button("Clear").Outline().OnClick((_, _, app) =>
                    _message.Update(app, (input, c) => input.SetText("", c))))
                .Child(_preview ? Ui.Div().Child(_message.Read(cx).Text) : Ui.Div()));
        return Kit.Root(content);
    }
}
