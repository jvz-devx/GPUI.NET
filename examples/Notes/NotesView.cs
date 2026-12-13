// The main window: a toolbar, a search field over a virtualized list of every note, and a multi-line editor. Unsaved
// edits are guarded by a confirmation dialog before switching notes, opening a file, creating a note or closing the window.
using Gpx;
using Gpx.ComponentKit;
using Gpx.Components;

namespace NotesExample;

public sealed class NotesView : IRender<NotesView>
{
    /// <summary>What the confirmation dialog will do once the user saves or discards the current note.</summary>
    public abstract record Pending;
    public sealed record SwitchTo(int Id) : Pending;
    public sealed record CloseMain : Pending;
    public sealed record OpenFromFile : Pending;
    public sealed record CreateNote : Pending;

    readonly Entity<NotesStore> _store;
    readonly Entity<NotesSettings> _settings;
    readonly Entity<TextInput> _search, _editor;
    readonly ListBoxState<int> _list = new();
    readonly ScrollHandle _editorScroll = new();
    readonly FocusHandle _focus;
    readonly Func<string> _folder;
    IReadOnlyList<int> _visible;
    string _query = "";
    string _saved = "";

    public int? CurrentId { get; private set; }
    public Pending? PendingAction { get; private set; }
    public string Status { get; private set; } = "";
    public IReadOnlyList<int> Visible => _visible;
    public bool IsDirty(App cx) => CurrentId is not null && _editor.Read(cx).Text != _saved;
    public Entity<TextInput> Editor => _editor;
    public Entity<TextInput> Search => _search;
    public ScrollHandle EditorScroll => _editorScroll;

    /// <param name="folder">The folder the file dialogs start in.</param>
    public NotesView(Entity<NotesStore> store, Entity<NotesSettings> settings, Func<string> folder, Window window, Context<NotesView> cx)
    {
        _store = store;
        _settings = settings;
        _folder = folder;
        _focus = cx.FocusHandle();
        _search = TextInput.New(cx, placeholder: "Search notes");
        _editor = TextInput.NewMultiLine(cx);
        _editor.Update(cx, (t, _) => { t.SoftWrap = true; t.AccessibleLabel = "Note"; });
        _visible = store.Read(cx).All;

        cx.Subscribe<TextInput, TextInputChanged>(_search, (self, _, e, c) => { self._query = e.Text; self.Refilter(c); });
        cx.Subscribe<TextInput, TextInputChanged>(_editor, (self, _, _, c) => c.Notify());
        cx.Observe(store, (self, _, c) => self.Refilter(c));
        cx.Observe(settings, (self, _, c) => c.Notify());
        var self = cx.Entity;
        window.OnShouldClose((w, app) => self.Update(app, (v, c) => v.AllowClose(w, c)));

        if (_visible.Count > 0) Load(_visible[0], cx);
        window.Focus(_editor.Read(cx).FocusHandle);
    }

    void Refilter(Context<NotesView> cx)
    {
        _visible = _store.Read(cx).Search(_query);
        cx.Notify();
    }

    void Load(int id, Context<NotesView> cx)
    {
        var body = _store.Read(cx).Get(id).Body;
        CurrentId = id;
        _saved = body;
        _list.Select(id);
        _editor.Update(cx, (t, c) => t.SetText(body, c));
        cx.Notify();
    }

    // Asks before throwing edits away: runs now when the note is saved, otherwise once the dialog is answered.
    void Guard(Pending action, Window window, Context<NotesView> cx)
    {
        if (!IsDirty(cx)) { Run(action, window, cx); return; }
        PendingAction = action;
        cx.Notify();
    }

    void Run(Pending action, Window window, Context<NotesView> cx)
    {
        switch (action)
        {
            case SwitchTo s: Load(s.Id, cx); break;
            case CloseMain: window.Close(); break;
            case OpenFromFile: PromptOpen(cx); break;
            case CreateNote:
                int id = _store.Update(cx, (s, c) => s.Add("", null, c));
                ClearQuery(cx);
                Refilter(cx);
                Load(id, cx);
                _list.ScrollToRevealItem(id);
                window.Focus(_editor.Read(cx).FocusHandle);
                break;
        }
    }

    enum Answer { Cancel, Discard, Save }

    void Resolve(Answer answer, Window window, Context<NotesView> cx)
    {
        var action = PendingAction;
        PendingAction = null;
        if (action is null) return;
        if (answer == Answer.Cancel)
        {
            if (CurrentId is { } id) _list.Select(id);
            cx.Notify();
            return;
        }
        if (answer == Answer.Save) SaveCurrent(cx);
        Run(action, window, cx);
        cx.Notify();
    }

    bool AllowClose(Window window, Context<NotesView> cx)
    {
        if (!IsDirty(cx)) return true;
        PendingAction = new CloseMain();
        cx.Notify();
        return false;
    }

    void SaveCurrent(Context<NotesView> cx)
    {
        if (CurrentId is not { } id) return;
        var text = _editor.Read(cx).Text;
        var path = _store.Read(cx).Get(id).Path;
        if (path is not null) File.WriteAllText(path, text);
        _store.Update(cx, (s, c) => s.Save(id, text, null, c));
        _saved = text;
        Status = path is null ? "Saved" : $"Saved to {Path.GetFileName(path)}";
        cx.Notify();
    }

    void PromptSaveAs(Context<NotesView> cx)
    {
        if (CurrentId is not { } id) return;
        string folder = _folder(), name = SafeFileName(_store.Read(cx).Get(id).Title) + ".txt";
        cx.Spawn(async (weak, app) =>
        {
            var path = await app.PromptForNewPath(folder, name);
            if (path is null) return;
            weak.TryUpdate(app, (v, c) =>
            {
                var text = v._editor.Read(c).Text;
                File.WriteAllText(path, text);
                v._store.Update(c, (s, sc) => s.Save(id, text, path, sc));
                if (v.CurrentId == id) v._saved = text;
                v.Status = $"Saved to {Path.GetFileName(path)}";
                c.Notify();
            });
        });
    }

    void PromptOpen(Context<NotesView> cx)
    {
        string folder = _folder();
        cx.Spawn(async (weak, app) =>
        {
            var paths = await app.PromptForPaths(new PathPromptOptions(Files: true, Directory: folder, Prompt: "Open"));
            if (paths is not [var path]) return;
            var text = File.ReadAllText(path).ReplaceLineEndings("\n");
            weak.TryUpdate(app, (v, c) =>
            {
                int id = v._store.Update(c, (s, sc) => s.Add(text, path, sc));
                v.ClearQuery(c);
                v.Refilter(c);
                v.Load(id, c);
                v._list.ScrollToRevealItem(id);
                v.Status = $"Opened {Path.GetFileName(path)}";
            });
        });
    }

    void ClearQuery(Context<NotesView> cx)
    {
        if (_query.Length == 0) return;
        _query = "";
        _search.Update(cx, (t, c) => t.SetText("", c));
    }

    int IndexOfVisible(int id)
    {
        for (int i = 0; i < _visible.Count; i++) if (_visible[i] == id) return i;
        return -1;
    }

    static string SafeFileName(string title)
    {
        var bad = Path.GetInvalidFileNameChars();
        var chars = title.Select(ch => bad.Contains(ch) ? '_' : ch).ToArray();
        return new string(chars).Trim() is { Length: > 0 } s ? s : "note";
    }

    void SelectionChanged(IReadOnlyCollection<int> selected, Window window, Context<NotesView> cx)
    {
        if (selected.Count != 1) return;
        int target = selected.First();
        if (target == CurrentId) return;
        Guard(new SwitchTo(target), window, cx);
        // While the dialog is open the list keeps showing the note being edited.
        if (PendingAction is not null && CurrentId is { } id) _list.Select(id);
    }

    public IIntoElement Render(Window window, Context<NotesView> cx)
    {
        var store = _store.Read(cx);
        var settings = _settings.Read(cx);
        bool dirty = IsDirty(cx);
        string title = CurrentId is { } cur ? store.Get(cur).Title : "No note";

        var toolbar = Ui.Div().Flex().FlexRow().ItemsCenter().Gap(8).P(8)
            .Child(Kit.Button("New").Id("new").OnClick(cx.Listener<ClickEvent>((v, _, w, c) => v.Guard(new CreateNote(), w, c))))
            .Child(Kit.Button("Open…").Id("open").OnClick(cx.Listener<ClickEvent>((v, _, w, c) => v.Guard(new OpenFromFile(), w, c))))
            .Child(Kit.Button("Save").Id("save").Primary().Disabled(!dirty).OnClick(cx.Listener<ClickEvent>((v, _, _, c) => v.SaveCurrent(c))))
            .Child(Kit.Button("Save as…").Id("save-as").OnClick(cx.Listener<ClickEvent>((v, _, _, c) => v.PromptSaveAs(c))))
            .Child(Ui.Div().Flex1())
            .Child(Kit.Button("Settings").Id("settings").Ghost().OnClick(cx.Listener<ClickEvent>((v, _, _, c) => NotesApp.OpenSettings(c, v._settings))));

        var sidebar = Ui.Div().Flex().FlexCol().Gap(8).W(Length.Px(300)).MinH(Length.Px(0)).P(8)
            .Child(Ui.Div().KeyContext(NotesKeys.SearchContext)
                .OnAction(cx.Listener<FocusList>((v, _, w, c) => v.FocusList(w, c)))
                .OnAction(cx.Listener<ClearSearch>((v, _, _, c) => v.ClearQuery(c)))
                .Child(Kit.TextField(_search).AriaLabel("Search notes")))
            .Child(Text("count", $"{_visible.Count:N0} of {store.Count:N0} notes").TextSize(Length.Px(12)))
            .Child(Kit.ListBox("notes", _list, _visible, id => store.Get(id).Title).AriaLabel("Notes").Fill()
                .OnSelectionChange(cx.Listener<IReadOnlyCollection<int>>((v, sel, w, c) => v.SelectionChanged(sel, w, c)))
                .OnActivate(cx.Listener<int>((v, _, w, c) => w.Focus(v._editor.Read(c).FocusHandle))));

        var editorFocus = _editor.Read(cx).FocusHandle;
        var editor = Ui.Div().Flex().FlexCol().Flex1().MinH(Length.Px(0)).P(8).Gap(8)
            .Child(Text("title", dirty ? title + " •" : title).FontWeight(FontWeight.Semibold))
            .Child(Ui.Div().Id("editor-scroll").TrackScroll(_editorScroll).Flex1().MinH(Length.Px(0)).OverflowYScroll().P(8).Rounded(6).Border(1)
                .TextSize(Length.Px(settings.FontSize))
                .OnMouseDown(MouseButton.Left, (_, w, _) => editorFocus.Focus(w))
                .Child(_editor));

        var status = Ui.Div().Flex().FlexRow().Gap(16).Px(8).Py(4).TextSize(Length.Px(12))
            .Child(Text("status", dirty ? "Edited" : Status))
            .Child(Ui.Div().Flex1())
            .Child(Text("appearance", $"{settings.FontSize:0} px · {(settings.Dark ? "Dark" : "Light")}"));

        var confirm = Kit.Dialog("unsaved", PendingAction is not null).Alert()
            .Title("Unsaved changes")
            .Description($"Save the changes to “{title}”?")
            .Footer(
                Kit.Button("Cancel").Id("confirm-cancel").Outline().OnClick(cx.Listener<ClickEvent>((v, _, w, c) => v.Resolve(Answer.Cancel, w, c))),
                Kit.Button("Discard").Id("confirm-discard").Destructive().OnClick(cx.Listener<ClickEvent>((v, _, w, c) => v.Resolve(Answer.Discard, w, c))),
                Kit.Button("Save").Id("confirm-save").Primary().OnClick(cx.Listener<ClickEvent>((v, _, w, c) => v.Resolve(Answer.Save, w, c))))
            .OnOpenChange(cx.Listener<bool>((v, open, w, c) => { if (!open) v.Resolve(Answer.Cancel, w, c); }));

        return Kit.Root(Ui.Div().Id("notes").KeyContext(NotesKeys.MainContext).TrackFocus(_focus)
            .OnAction(cx.Listener<SaveNote>((v, _, _, c) => v.SaveCurrent(c)))
            .OnAction(cx.Listener<SaveNoteAs>((v, _, _, c) => v.PromptSaveAs(c)))
            .OnAction(cx.Listener<OpenFile>((v, _, w, c) => v.Guard(new OpenFromFile(), w, c)))
            .OnAction(cx.Listener<NewNote>((v, _, w, c) => v.Guard(new CreateNote(), w, c)))
            .OnAction(cx.Listener<FocusSearch>((v, _, w, c) => v._search.Read(c).FocusHandle.Focus(w)))
            .OnAction(cx.Listener<OpenSettings>((v, _, _, c) => NotesApp.OpenSettings(c, v._settings)))
            .OnAction(cx.Listener<CloseWindow>((v, _, w, c) => { if (v.AllowClose(w, c)) w.Close(); }))
            .SizeFull().Flex().FlexCol()
            .Child(toolbar)
            .Child(Ui.Div().Flex().FlexRow().Flex1().MinH(Length.Px(0)).Child(sidebar).Child(editor))
            .Child(status)
            .Child(confirm));
    }

    // A line of text that screen readers (and the UI tests) can find by its text.
    static Div Text(string id, string text) => Ui.Div().Id(id).Role(AccessibilityRole.StaticText).AriaLabel(text).Child(text);

    void FocusList(Window window, Context<NotesView> cx)
    {
        if (_visible.Count == 0) return;
        if (CurrentId is { } id && IndexOfVisible(id) >= 0) { _list.Select(id); _list.ScrollToRevealItem(id); }
        _list.FocusHandle?.Focus(window);
        cx.Notify();
    }
}
