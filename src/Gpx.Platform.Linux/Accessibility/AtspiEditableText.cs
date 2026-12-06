using System.Text;
using Gpx.Platform.Linux.DBus;

namespace Gpx.Platform.Linux.Accessibility;

internal sealed partial class AtspiWindow
{
    // EditableText arguments are basic D-Bus types. This table also describes the interface
    // to clients that discover the call signatures through Introspect.
    internal static readonly IReadOnlyDictionary<string, string> EditSignatures = new Dictionary<string, string>
    {
        ["SetTextContents"] = "s", ["InsertText"] = "isi", ["CopyText"] = "ii",
        ["CutText"] = "ii", ["DeleteText"] = "ii", ["PasteText"] = "i",
    };

    DBusMessage EditText(Served s, int index, DBusMessage m)
    {
        if (m.Member is null || !EditSignatures.TryGetValue(m.Member, out var signature)) return NotImplemented(m);
        if (m.Signature != signature) return m.CreateError(Atspi.ErrorInvalidArgs, $"{m.Member} expects {signature}");

        DBusMessage Refused() => m.Member == "CopyText"
            ? m.CreateError(Atspi.ErrorInvalidArgs, "Cannot copy this text range")
            : m.CreateReply("b", false);

        // Only the active field has an input handler. Read its current text for each command:
        // two edits can arrive before another accessibility tree or caret snapshot.
        if (s.Tree.Focused != index || !_host.IsUiThread || !_host.IsActive ||
            _host.InputHandler is not { IsSecure: false, AcceptsTextInput: true } input) return Refused();
        var raw = input.TextForRange(new Utf16Range(0, int.MaxValue), out var adjusted);
        if (raw is null || adjusted.Start != 0 || adjusted.End != raw.Length) return Refused();
        var doc = new AtspiText(raw);
        var args = m.ReadBody();
        int start = m.Member == "SetTextContents" ? 0 : (int)args[0];
        int end = m.Member switch
        {
            "SetTextContents" => doc.Length,
            "CopyText" or "DeleteText" or "CutText" => (int)args[1],
            _ => start,
        };
        if (start < 0 || end < start || end > doc.Length) return Refused();

        string replacement = "";
        switch (m.Member)
        {
            case "SetTextContents": replacement = (string)args[0]; break;
            case "InsertText":
                // AT-SPI positions count Unicode scalars, but InsertText's length limits UTF-8 bytes.
                if (Utf8Prefix((string)args[1], (int)args[2]) is not { } prefix) return Refused();
                replacement = prefix;
                break;
            case "CopyText" or "CutText":
                if (!_host.TryWriteClipboardText(doc.Sub(start, end))) return Refused();
                if (m.Member == "CopyText") return m.CreateReply();
                break;
            case "PasteText":
                if (_host.ReadClipboardText() is not { } clipboard) return Refused();
                replacement = clipboard;
                break;
        }
        input.ReplaceTextInRange(new Utf16Range(doc.ToUtf16(start), doc.ToUtf16(end)), replacement);
        return m.CreateReply("b", true);
    }

    static string? Utf8Prefix(string text, int bytes)
    {
        if (bytes == -1) return text;
        if (bytes < 0) return null;
        int length = 0;
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (bytes == 0) break;
            if (bytes < rune.Utf8SequenceLength) return null;
            bytes -= rune.Utf8SequenceLength;
            length += rune.Utf16SequenceLength;
        }
        return text[..length];
    }
}
