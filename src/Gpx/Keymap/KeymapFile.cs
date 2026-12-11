// Keymap text loader. Format mirrors the shape of Zed keymap files (behavior only):
// [ { "context": "Editor && mode == full", "bindings": { "cmd-z": "editor::Undo", "ctrl-k up": ["editor::MoveBy", {"lines": 3}],
//     "cmd-w": null } } ]
// A null binding becomes NoAction (disables lower-precedence bindings for those keystrokes); ["gpx::Unbind", "editor::Undo"] becomes
// Unbind (disables only lower bindings of that action). Uses JsonDocument (AOT-safe).
using System.Text.Json;

namespace Gpx;

/// <summary>Loads key bindings from keymap JSON (blocks with an optional "context" and a "bindings" object mapping keystrokes to an action name or [name, args]).</summary>
public static class KeymapFile
{
    /// <summary>Parses keymap JSON into bindings. Errors (bad JSON, unknown action, bad keystroke or predicate) are collected
    /// per binding in <paramref name="errors"/>; valid bindings are still returned.</summary>
    public static IReadOnlyList<KeyBinding> Parse(string json, ActionRegistry registry, ICollection<string>? errors = null)
    {
        var result = new List<KeyBinding>();
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new FormatException("keymap must be a JSON array of sections");
        int sectionIx = 0;
        foreach (var section in doc.RootElement.EnumerateArray())
        {
            sectionIx++;
            if (section.ValueKind != JsonValueKind.Object) { errors?.Add($"section {sectionIx}: not an object"); continue; }
            // System.Text.Json throws InvalidOperationException for a string it cannot turn into UTF-16 (an escaped lone
            // surrogate, "\ud800"); here and per binding below that is reported like any other bad entry.
            string? context = null;
            if (section.TryGetProperty("context", out var c) && c.ValueKind == JsonValueKind.String)
                try { context = c.GetString(); }
                catch (InvalidOperationException e) { errors?.Add($"section {sectionIx}: context: {e.Message}"); continue; }
            if (!section.TryGetProperty("bindings", out var bindings) || bindings.ValueKind != JsonValueKind.Object)
            { errors?.Add($"section {sectionIx}: missing \"bindings\" object"); continue; }
            foreach (var prop in bindings.EnumerateObject())
            {
                string keys = "?";
                try
                {
                    keys = prop.Name;
                    IAction action = prop.Value.ValueKind switch
                    {
                        JsonValueKind.Null => new NoAction(),
                        JsonValueKind.Array when prop.Value.GetArrayLength() >= 1 && prop.Value[0].ValueKind == JsonValueKind.String
                                                 && prop.Value[0].GetString() == Unbind.KeymapName =>
                            prop.Value.GetArrayLength() == 2 && prop.Value[1].ValueKind == JsonValueKind.String && prop.Value[1].GetString() is { Length: > 0 } target
                                ? new Unbind(target)
                                : throw new ActionBuildException($"{Unbind.KeymapName} takes one argument, the action name to unbind: [\"{Unbind.KeymapName}\", \"editor::Undo\"]"),
                        JsonValueKind.String => registry.Build(prop.Value.GetString()!),
                        JsonValueKind.Array when prop.Value.GetArrayLength() >= 1 && prop.Value[0].ValueKind == JsonValueKind.String =>
                            registry.Build(prop.Value[0].GetString()!, prop.Value.GetArrayLength() > 1 ? prop.Value[1].Clone() : null),
                        _ => throw new ActionBuildException("binding value must be an action name, [name, args] or null"),
                    };
                    result.Add(new KeyBinding(keys, action, context));
                }
                catch (Exception e) when (e is ActionBuildException or FormatException or InvalidOperationException)
                {
                    errors?.Add($"section {sectionIx} ({context ?? "global"}): \"{keys}\": {e.Message}");
                }
            }
        }
        return result;
    }
}
