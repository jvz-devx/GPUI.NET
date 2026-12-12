// Window prompts (GPUI: Window::prompt, App::set_prompt_builder, gpui/src/window/prompts.rs).
// Behaviour follows GPUI (native dialog first, else an in-window prompt drawn above the root; a custom builder
// replaces both). The code and the fallback's look are Gpx's own.
namespace Gpx;

/// <summary>Emitted by a prompt view when the user picked an answer: the index into the answers (GPUI: PromptResponse).</summary>
public readonly record struct PromptResponse(int Index);

/// <summary>
/// Builds an in-window prompt (GPUI: the closure given to set_prompt_builder): create a view that emits
/// <see cref="PromptResponse"/> and return <c>handle.WithView(view, focus, window, cx)</c>.
/// </summary>
public delegate RenderablePrompt PromptBuilder(PromptLevel level, string message, string? detail, IReadOnlyList<PromptButton> answers,
    PromptHandle handle, Window window, App cx);

/// <summary>Connects a prompt view to the Task that Window.Prompt returned (GPUI: PromptHandle).</summary>
public sealed class PromptHandle
{
    readonly TaskCompletionSource<int> _result;
    internal PromptHandle(TaskCompletionSource<int> result) => _result = result;

    /// <summary>
    /// Shows view as the window's prompt (GPUI: PromptHandle::with_view). Focus moves to focus; the first
    /// <see cref="PromptResponse"/> the view emits completes the prompt's Task, removes the prompt and gives focus back
    /// to the element that had it before. The caller retains ownership of the view; answering, replacing or closing
    /// the prompt does not release it.
    /// </summary>
    public RenderablePrompt WithView<V>(Entity<V> view, FocusHandle focus, Window window, App cx) where V : class, IRender<V>, IEventEmitter<PromptResponse>
    {
        ArgumentNullException.ThrowIfNull(view); ArgumentNullException.ThrowIfNull(focus); ArgumentNullException.ThrowIfNull(window);
        var previous = window.FocusedHandle;
        var prompt = new RenderablePrompt(view.ToAnyView(), _result) { PreviousFocus = previous, Focus = focus };
        prompt.Subscription = cx.Subscribe<V, PromptResponse>(view, (_, response, _) =>
        {
            if (!prompt.Finished) window.FinishPrompt(prompt, previous, response.Index);
        });
        window.Focus(focus);
        return prompt;
    }
}

/// <summary>A prompt view ready to be drawn in a window (GPUI: RenderablePromptHandle).</summary>
public sealed class RenderablePrompt
{
    internal RenderablePrompt(AnyView view, TaskCompletionSource<int> result) { View = view; Result = result; }
    /// <summary>The prompt's view.</summary>
    public AnyView View { get; }
    internal TaskCompletionSource<int> Result { get; }
    internal Subscription? Subscription;
    internal FocusHandle? PreviousFocus;
    internal FocusHandle? Focus; // the handle WithView focused
    internal bool OwnsView;
    internal bool Finished;
    internal void Complete(App app, int? answer = null)
    {
        if (Finished) return;
        Finished = true;
        var subscription = Subscription;
        Subscription = null;
        try
        {
            subscription?.Dispose();
            if (OwnsView) View.Entity.Release(app);
        }
        finally
        {
            if (answer is { } index) Result.TrySetResult(index);
            else Result.TrySetCanceled();
        }
    }
}

public partial class App
{
    /// <summary>
    /// Draws every Window.Prompt with builder inside the window instead of a native dialog or the built-in prompt
    /// (GPUI: set_prompt_builder). Use <see cref="FallbackPrompt.Builder"/> to always get the built-in one.
    /// </summary>
    /// <param name="builder">Builds the in-window prompt for each Window.Prompt call.</param>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is null; use <see cref="ResetPromptBuilder"/> instead.</exception>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void SetPromptBuilder(PromptBuilder builder)
    {
        Core.CheckThread(nameof(SetPromptBuilder));
        Core.SetPromptBuilder(builder ?? throw new ArgumentNullException(nameof(builder)));
    }
    /// <summary>Back to native dialogs with the built-in in-window prompt as fallback (GPUI: reset_prompt_builder).</summary>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    public void ResetPromptBuilder() { Core.CheckThread(nameof(ResetPromptBuilder)); Core.SetPromptBuilder(null); }
}

/// <summary>
/// The built-in in-window prompt (GPUI: FallbackPromptRenderer): a dimmed backdrop that blocks the mouse, and a centered card
/// with the message, the detail and one button per answer. Gpx extension: Enter picks the first Ok button (else the
/// first button), Escape picks the Cancel button. Screen readers see a dialog (alert dialog for Critical) named by the message,
/// described by the detail, with one button per answer.
/// </summary>
public sealed class FallbackPrompt : IRender<FallbackPrompt>, IEventEmitter<PromptResponse>
{
    /// <summary>A builder that always uses this prompt (GPUI: fallback_prompt_renderer).</summary>
    public static readonly PromptBuilder Builder = Build;

    static RenderablePrompt Build(PromptLevel level, string message, string? detail, IReadOnlyList<PromptButton> answers, PromptHandle handle, Window window, App cx)
    {
        var focus = cx.FocusHandle();
        var view = cx.Core.NewEntity<FallbackPrompt>(null, _ => new FallbackPrompt(level, message, detail, answers, focus), window);
        try
        {
            var prompt = handle.WithView(view, focus, window, cx);
            prompt.OwnsView = true;
            return prompt;
        }
        catch (Exception error)
        {
            try { view.Release(cx); }
            catch (Exception cleanup) { CallbackErrors.PreservePrimary(error, cleanup); }
            throw;
        }
    }

    FallbackPrompt(PromptLevel level, string message, string? detail, IReadOnlyList<PromptButton> answers, FocusHandle focus)
    { Level = level; Message = message; Detail = detail; Answers = answers.ToArray(); Focus = focus; }

    /// <summary>The prompt's level (the built-in look does not change with it, as in GPUI).</summary>
    public PromptLevel Level { get; }
    /// <summary>The main text.</summary>
    public string Message { get; }
    /// <summary>The smaller text under it, if any.</summary>
    public string? Detail { get; }
    /// <summary>The buttons, in order.</summary>
    public IReadOnlyList<PromptButton> Answers { get; }
    /// <summary>The card's focus handle (focused while the prompt shows).</summary>
    public FocusHandle Focus { get; }

    /// <summary>Index of the button Enter picks: the first Ok button, else the first button; -1 with no buttons.</summary>
    public int DefaultIndex
    {
        get
        {
            for (int i = 0; i < Answers.Count; i++) if (Answers[i].Kind == PromptButtonKind.Ok) return i;
            return Answers.Count > 0 ? 0 : -1;
        }
    }
    /// <summary>Index of the button Escape picks: the first Cancel button; -1 if there is none.</summary>
    public int CancelIndex
    {
        get
        {
            for (int i = 0; i < Answers.Count; i++) if (Answers[i].IsCancel) return i;
            return -1;
        }
    }

    /// <inheritdoc/>
    public IIntoElement Render(Window window, Context<FallbackPrompt> cx)
    {
        var self = cx.Entity;
        void Answer(int i, App app) => self.Update(app, (_, c) => c.Emit(new PromptResponse(i)));
        var card = Ui.Div().Id("gpx-prompt-card").TrackFocus(Focus).CursorDefault()
            .Role(Level == PromptLevel.Critical ? AccessibilityRole.AlertDialog : AccessibilityRole.Dialog).AriaLabel(Message)
            .W72().Bg(Rgba.White).TextColor(Rgba.Black).RoundedLg().OverflowHidden().P3().ShadowLg()
            .OnKeyDown((e, w, app) =>
            {
                int pick = e.Keystroke.Key switch { "enter" => DefaultIndex, "escape" => CancelIndex, _ => -1 };
                if (pick >= 0) { Answer(pick, app); app.StopPropagation(); }
            })
            .Child(Ui.Div().Flex().JustifyAround().Child(Ui.Div().OverflowHidden().Child(Message)));
        if (Detail is { } d) card = card.AriaDescription(d).Child(Ui.Div().Flex().JustifyAround().TextSm().Mb2().Child(d));
        for (int i = 0; i < Answers.Count; i++)
        {
            int ix = i;
            card = card.Child(Ui.Div().Id(("gpx-prompt-button", ix)).Flex().JustifyAround().Border1().BorderColor(new Rgba(0.2f, 0.2f, 0.2f, 0.5f))
                .Mt1().RoundedSm().CursorPointer().TextSm().Role(AccessibilityRole.Button).AriaLabel(Answers[ix].Label).Child(Answers[ix].Label)
                .OnClick((_, _, app) => { Answer(ix, app); app.StopPropagation(); }));
        }
        return Ui.Div().Id("gpx-prompt").SizeFull()
            .Child(Ui.Div().Id("gpx-prompt-backdrop").Absolute().Top0().Left0().SizeFull().Bg(new Rgba(0.5f, 0.5f, 0.5f, 0.6f)).Occlude())
            .Child(Ui.Div().Absolute().Top0().Left0().SizeFull().Flex().FlexCol().JustifyCenter()
                .Child(Ui.Div().Flex().JustifyCenter().Child(card)));
    }
}

public sealed partial class Window
{
    RenderablePrompt? _prompt;
    AnyElement? _promptElement;

    /// <summary>True while an in-window prompt shows (GPUI: has_active_prompt). Native dialogs do not count.</summary>
    public bool HasActivePrompt => _prompt is not null;

    /// <summary>
    /// Asks the user to pick one of answers (GPUI: window.prompt). Without a custom builder (App.SetPromptBuilder) the
    /// platform's native dialog is used when it has one; otherwise the prompt is drawn in this window above everything else,
    /// blocks the mouse to the content behind it and takes focus until answered. The Task completes with the picked index; it
    /// is cancelled when another prompt replaces this one or the window closes. Pass the buttons as a list or inline; strings
    /// become Other buttons:
    /// <c>window.Prompt(PromptLevel.Warning, "Discard changes?", null, PromptButton.Ok("Discard"), PromptButton.Cancel("Keep"))</c>.
    /// </summary>
    /// <param name="level">The prompt's severity; passed to the native dialog or the builder.</param>
    /// <param name="message">The main text.</param>
    /// <param name="detail">Smaller text under the message, or null.</param>
    /// <param name="answers">The buttons, in order.</param>
    /// <returns>A task that completes with the index into <paramref name="answers"/> of the picked button. It is already
    /// cancelled when the window is closed. Continuations of an in-window prompt run asynchronously.</returns>
    /// <exception cref="InvalidOperationException">Called off the UI thread.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="message"/> or <paramref name="answers"/> is null.</exception>
    /// <remarks>An exception thrown by a custom <see cref="PromptBuilder"/> propagates from this call.</remarks>
    public Task<int> Prompt(PromptLevel level, string message, string? detail, params IReadOnlyList<PromptButton> answers)
    {
        _core.CheckThread("Window.Prompt");
        ArgumentNullException.ThrowIfNull(message); ArgumentNullException.ThrowIfNull(answers);
        if (IsClosed) return Task.FromCanceled<int>(new CancellationToken(true));
        var builder = _core.PromptBuilder;
        if (builder is null)
        {
            if (PlatformWindow.Prompt(level, message, detail, answers) is { } native) return native;
            builder = FallbackPrompt.Builder;
        }
        return _core.Batch(() =>
        {
            var result = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            var prompt = builder(level, message, detail, answers, new PromptHandle(result), this, _core.Root);
            if (IsClosed) prompt.Complete(_core.Root);
            else
            {
                var old = _prompt;
                _prompt = prompt;
                if (old is not null && !ReferenceEquals(old, prompt)) old.Complete(_core.Root);
                Refresh();
            }
            return result.Task;
        });
    }

    internal void FinishPrompt(RenderablePrompt prompt, FocusHandle? previousFocus, int answer)
    {
        try
        {
            if (!ReferenceEquals(_prompt, prompt) || IsClosed) return;
            _prompt = null;
            if (previousFocus is not null) Focus(previousFocus); else Blur();
            Refresh();
        }
        finally { prompt.Complete(_core.Root, answer); }
    }

    // Laid out against the whole window and prepainted after the root and deferred draws, so its hitboxes are on top
    // (GPUI draws the prompt element after the root in draw_roots).
    void PrepaintPrompt(App cx)
    {
        _promptElement = null;
        if (_prompt is not { } p) return;
        if (p.View.Entity.IsReleased) { CancelReleasedPrompt(p); return; } // a caller-owned view was released: cancel like a close
        var el = p.View.IntoElement();
        el.PrepaintAsRoot(Point.Zero, AvailableSize.Definite(_viewport), this, cx);
        _promptElement = el;
    }

    void PaintPrompt(App cx)
    {
        if (_promptElement is not { } el) return;
        _promptElement = null;
        el.Paint(this, cx);
    }

    void ClosePrompt()
    {
        var p = _prompt; _prompt = null; _promptElement = null;
        p?.Complete(_core.Root);
    }

    // A cancel, not an answer. While focus is still on the prompt's handle or inside the prompt (as of the last drawn
    // frame), it goes back to the element that had it before, else nowhere: left there, key dispatch would target a view
    // that is gone. Focus the app moved elsewhere after the prompt took it, even in the update that released the view,
    // stays where the app put it. (Window teardown calls ClosePrompt directly: a closed window has no focus to give back.)
    void CancelReleasedPrompt(RenderablePrompt prompt)
    {
        try
        {
            if (prompt.Focus is { } own && FocusContains(own, FocusedHandle))
            {
                if (prompt.PreviousFocus is { } previous) Focus(previous); else Blur();
            }
        }
        finally { ClosePrompt(); }
    }
}
