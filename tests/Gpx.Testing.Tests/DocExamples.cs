// Compiled counterparts of the <example> blocks in the XML docs of Gpx, Gpx.Kit, Gpx.Testing and Gpx.Components. The tests
// below run them headless, and "every <example> block is compiled here" fails when an example's code is not found in this file
// line for line (lines trimmed, blank lines ignored). Change an example in both places, or the build of the docs breaks this test.
namespace Gpx.Testing.Tests.DocSamples;

using System.Xml.Linq;
using Gpx.ComponentKit;
using Gpx.Components;
using Gpx.Headless;

// IRender<T>, Ui.Div, InteractiveElementExtensions.OnClick, Context<T>.Listener, Context<T>.Notify
public sealed class CounterView : IRender<CounterView>
{
    public int Count { get; private set; }

    public IIntoElement Render(Window window, Context<CounterView> cx) =>
        Ui.Div().Flex().Gap2().P4()
            .Child(Ui.Div().Id("count").Role(AccessibilityRole.StaticText).AriaLabel($"Count: {Count}").Child($"Count: {Count}"))
            .Child(Ui.Div().Id("increment").Role(AccessibilityRole.Button).AriaLabel("Increment").Child("+")
                .OnClick(cx.Listener<ClickEvent>((self, e, window, cx) =>
                {
                    self.Count++;
                    cx.Notify();
                })));
}

// App.New, Entity<T>.Update, Entity<T>.Read
public sealed class TodoList
{
    public List<string> Items { get; } = [];
}

// Context<T>.Observe
public sealed class TodoCount : IRender<TodoCount>
{
    readonly Entity<TodoList> _todos;
    public int Changes { get; private set; }

    public TodoCount(Entity<TodoList> todos, Context<TodoCount> cx)
    {
        _todos = todos;
        // Re-render whenever the list notifies. The subscription ends when either entity is released.
        cx.Observe(todos, (self, todos, cx) =>
        {
            self.Changes++;
            cx.Notify();
        }).Detach();
    }

    public IIntoElement Render(Window window, Context<TodoCount> cx) =>
        Ui.Div().Child($"{_todos.Read(cx).Items.Count} items");
}

// ContextExtensions.Emit
public sealed record SearchChanged(string Query);

public sealed class SearchBox : IEventEmitter<SearchChanged>
{
    public string Query { get; private set; } = "";

    public void SetQuery(string query, Context<SearchBox> cx)
    {
        Query = query;
        cx.Emit(new SearchChanged(query));
    }
}

// Context<T>.Subscribe
public sealed class SearchResults
{
    public string LastQuery { get; private set; } = "";

    public SearchResults(Entity<SearchBox> search, Context<SearchResults> cx)
    {
        cx.Subscribe<SearchBox, SearchChanged>(search, (self, search, e, cx) =>
        {
            self.LastQuery = e.Query;
            cx.Notify();
        }).Detach();
    }
}

// Context<T>.Spawn, BackgroundExecutor.Run, WeakEntity<T>.TryUpdate
public sealed class WordCount(string text)
{
    public int? Words { get; private set; }

    public void Start(Context<WordCount> cx)
    {
        cx.Spawn(async (weak, app) =>
        {
            // Count off the UI thread, then apply the result if the entity is still alive.
            int words = await app.BackgroundExecutor.Run(() => text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
            weak.TryUpdate(app, (self, cx) =>
            {
                self.Words = words;
                cx.Notify();
            });
        });
    }
}

// KeyBinding, App.BindKeys, DivInteractivityExtensions.OnAction
public sealed record SaveNote : IAction;

public sealed class NotesEditor : IRender<NotesEditor>
{
    readonly FocusHandle _focus;
    public int Saves { get; private set; }

    public NotesEditor(Window window, Context<NotesEditor> cx)
    {
        _focus = cx.FocusHandle();
        window.Focus(_focus);
    }

    public IIntoElement Render(Window window, Context<NotesEditor> cx) =>
        // The "NotesEditor" bindings apply while focus is inside this element.
        Ui.Div().Id("notes").KeyContext("NotesEditor").TrackFocus(_focus).SizeFull()
            .OnAction(cx.Listener<SaveNote>((self, action, window, cx) => self.Saves++));
}

// Locator.Fill
public sealed class EmailForm : IRender<EmailForm>
{
    public Entity<TextInput> Email { get; }

    public EmailForm(Context<EmailForm> cx)
    {
        Email = TextInput.New(cx, "", "you@example.com");
        Email.Read(cx).AccessibleLabel = "Email";
    }

    public IIntoElement Render(Window window, Context<EmailForm> cx) =>
        Ui.Div().P4().Child(Ui.Div().W(Length.Px(240)).H(Length.Px(28)).Child(Email));
}

// Kit.Root, Kit.Button, Kit.Dialog
public sealed class DeleteFileView : IRender<DeleteFileView>
{
    public bool Confirming { get; private set; }
    public int Deleted { get; private set; }

    public IIntoElement Render(Window window, Context<DeleteFileView> cx) =>
        Kit.Root(Ui.Div().P4()
            .Child(Kit.Button("Delete").Destructive()
                .OnClick(cx.Listener<ClickEvent>((self, _, _, cx) => { self.Confirming = true; cx.Notify(); })))
            .Child(Kit.Dialog("confirm-delete", Confirming)
                .Title("Delete file?")
                .Description("This cannot be undone.")
                .OnOpenChange(cx.Listener<bool>((self, open, _, cx) => { self.Confirming = open; cx.Notify(); }))
                .Footer(
                    Kit.Button("Cancel").Outline()
                        .OnClick(cx.Listener<ClickEvent>((self, _, _, cx) => { self.Confirming = false; cx.Notify(); })),
                    Kit.Button("Delete file").Destructive()
                        .OnClick(cx.Listener<ClickEvent>((self, _, _, cx) => { self.Deleted++; self.Confirming = false; cx.Notify(); })))));
}

static class DocExampleTests
{
    // Application.Run, App.OpenWindow. Compiled only: Run blocks until the application quits.
    static void RunApplication(IPlatform platform)
    {
        Application.New(platform).Run(cx =>
        {
            cx.OpenWindow(
                new WindowOptions { Title = "Counter", Bounds = new Bounds(200, 200, 360, 240) },
                (window, cx) => cx.New(() => new CounterView()));
            cx.Activate(true);
        });
    }

    public static void Register(TestRegistry t) => t.Group("doc examples", t =>
    {
        t.Test("every <example> block in the XML docs is compiled here line for line", () =>
        {
            var source = Normalize(File.ReadAllText(TestFiles.Find("tests/Gpx.Testing.Tests/DocExamples.cs")));
            int examples = 0;
            var missing = new List<string>();
            foreach (var assembly in new[] { "Gpx", "Gpx.Kit", "Gpx.Testing", "Gpx.Components" })
            {
                var path = Path.Combine(AppContext.BaseDirectory, assembly + ".xml");
                Assert.True(File.Exists(path), $"{path} is missing: the build copies each referenced library's XML docs next to the test binary");
                foreach (var member in XDocument.Load(path).Descendants("member"))
                    foreach (var code in member.Elements("example").Descendants("code"))
                    {
                        examples++;
                        if (!ContainsRun(source, Normalize(code.Value))) missing.Add(member.Attribute("name")?.Value ?? "?");
                    }
            }
            Assert.True(examples >= 20, $"only {examples} <example><code> blocks found in the XML docs; expected the documented entry points");
            Assert.True(missing.Count == 0, "These members have an <example> whose code is not in tests/Gpx.Testing.Tests/DocExamples.cs " +
                "(copy it there so it compiles):\n  " + string.Join("\n  ", missing));
        });

        t.Test("the application example compiles", () =>
        {
            Action<IPlatform> run = RunApplication;
            Assert.True(run is not null);
        });

        t.Test("counter: UiSession, Locator.Click, Expect.ToHaveText", () =>
        {
            using var ui = UiSession.OpenHeadless<CounterView>((window, cx) => new CounterView(), out var view);
            ui.GetByRole(AccessibilityRole.Button, "Increment").Click();
            ui.Expect(ui.GetByRole(AccessibilityRole.StaticText)).ToHaveText("Count: 1");
            Assert.Equal(1, view.Read(ui.App).Count);
        });

        t.Test("entities: New, Update, Read", () =>
        {
            using var test = TestAppContext.New();
            test.Update(cx =>
            {
                Entity<TodoList> todos = cx.New(() => new TodoList());
                todos.Update(cx, (list, cx) =>
                {
                    list.Items.Add("Write docs");
                    cx.Notify();
                });
                int count = todos.Read(cx).Items.Count;
                Assert.Equal(1, count);
            });
        });

        t.Test("Observe runs after the observed entity notifies", () =>
        {
            using var test = TestAppContext.New();
            var todos = test.New(() => new TodoList());
            var counter = test.New<TodoCount>(cx => new TodoCount(todos, cx));
            test.Update(app => todos.Update(app, (list, cx) => { list.Items.Add("a"); cx.Notify(); }));
            Assert.Equal(1, test.Read(counter).Changes);
        });

        t.Test("Emit reaches Subscribe", () =>
        {
            using var test = TestAppContext.New();
            var search = test.New(() => new SearchBox());
            var results = test.New<SearchResults>(cx => new SearchResults(search, cx));
            test.Update(app => search.Update(app, (box, cx) => box.SetQuery("gpx", cx)));
            Assert.Equal("gpx", test.Read(results).LastQuery);
        });

        t.Test("Spawn awaits BackgroundExecutor.Run and applies the result with TryUpdate", () =>
        {
            using var test = TestAppContext.New(seed: 7);
            var count = test.New(() => new WordCount("one two  three"));
            test.Update(app => count.Update(app, (c, cx) => c.Start(cx)));
            test.RunUntilParked();
            Assert.Equal(3, test.Read(count).Words);
        });

        t.Test("KeyBinding and BindKeys dispatch to OnAction in the key context", () =>
        {
            using var test = TestAppContext.New();
            test.Update(cx =>
            {
                cx.BindKeys(
                    new KeyBinding("secondary-s", new SaveNote(), "NotesEditor"),
                    new KeyBinding("ctrl-alt-s", new SaveNote(), "NotesEditor"));
            });
            var editor = test.OpenWindow((window, app) => app.New<NotesEditor>(cx => new NotesEditor(window, cx)));
            test.Draw();
            test.SimulateKeystrokes("secondary-s");
            test.SimulateKeystrokes("ctrl-alt-s");
            Assert.Equal(2, editor.Read(test.App).Saves);
        });

        t.Test("Locator.Fill types into a labelled text input", () =>
        {
            using var ui = UiSession.OpenHeadless<EmailForm>((window, cx) => new EmailForm(cx), out var form,
                setup: TextInputActions.EnsureBindings);
            ui.GetByLabel("Email").Fill("ada@example.com");
            ui.Expect(ui.GetByLabel("Email")).ToHaveValue("ada@example.com");
            Assert.Equal("ada@example.com", form.Read(ui.App).Email.Read(ui.App).Text);
        });

        t.Test("Kit: Root hosts the Dialog that a Button opens", () =>
        {
            using var ui = UiSession.OpenHeadless<DeleteFileView>((window, cx) => new DeleteFileView(), out var view);
            ui.GetByRole(AccessibilityRole.Button, "Delete").Click();
            ui.Expect(ui.GetByRole(AccessibilityRole.Dialog, "Delete file?")).ToBeVisible();
            ui.GetByRole(AccessibilityRole.Button, "Delete file").Click();
            ui.Expect(ui.GetByRole(AccessibilityRole.Dialog)).ToBeHidden();
            Assert.Equal(1, view.Read(ui.App).Deleted);
            Assert.False(view.Read(ui.App).Confirming);
        });
    });

    static string[] Normalize(string text) =>
        text.Replace("\r\n", "\n").Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).ToArray();

    static bool ContainsRun(string[] source, string[] run)
    {
        if (run.Length == 0) return false;
        for (int start = 0; start + run.Length <= source.Length; start++)
        {
            int i = 0;
            while (i < run.Length && source[start + i] == run[i]) i++;
            if (i == run.Length) return true;
        }
        return false;
    }
}
