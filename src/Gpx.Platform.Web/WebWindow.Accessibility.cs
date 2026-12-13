using System.Buffers;
using System.Runtime.InteropServices.JavaScript;
using System.Text;
using System.Text.Json;

namespace Gpx.Platform.Web;

internal sealed partial class WebWindow
{
    IPlatformAccessibility? _accessibility;
    public IPlatformAccessibility? Accessibility
    {
        get => _accessibility;
        set
        {
            if (_accessibility != null) _accessibility.TreeChanged -= Mirror;
            _accessibility = value;
            if (value == null) return;
            value.TreeChanged += Mirror;
            value.Active = true;
        }
    }

    // One interop call per changed tree. Never extract document text from an input handler.
    static void Mirror(AccessibilityTree tree)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartArray();
            foreach (var node in tree.Nodes)
            {
                json.WriteStartObject();
                json.WriteString("id", node.Id);
                json.WriteNumber("parent", node.Parent);
                json.WriteString("role", WebInput.Role(node.Role));
                json.WriteString("label", node.Label);
                json.WriteNumber("x", node.Bounds.Left);
                json.WriteNumber("y", node.Bounds.Top);
                json.WriteNumber("w", node.Bounds.Width);
                json.WriteNumber("h", node.Bounds.Height);
                if (node.Focused) json.WriteBoolean("focused", true);
                json.WriteStartObject("aria");
                if (node.Disabled) json.WriteBoolean("disabled", true);
                if (node.Selected is { } selected) json.WriteBoolean("selected", selected);
                if (node.Expanded is { } expanded) json.WriteBoolean("expanded", expanded);
                if (node.Toggled is { } check) json.WriteString("checked", check.ToString().ToLowerInvariant());
                if (node.NumericValue is { } number && double.IsFinite(number)) json.WriteNumber("valuenow", number);
                if (node.MinValue is { } min && double.IsFinite(min)) json.WriteNumber("valuemin", min);
                if (node.MaxValue is { } max && double.IsFinite(max)) json.WriteNumber("valuemax", max);
                if (node.Description != null) json.WriteString("description", node.Description);
                if (node.Placeholder != null) json.WriteString("placeholder", node.Placeholder);
                json.WriteEndObject();
                json.WriteEndObject();
            }
            json.WriteEndArray();
        }
        MirrorTree(Encoding.UTF8.GetString(buffer.WrittenSpan));
    }

    [JSImport("mirrorTree", "gpx")]
    static partial void MirrorTree(string nodes);

    [JSExport]
    internal static void AccessibleAction(string id, bool focus) => WebPlatform.Dispatch(w =>
        w.Accessibility?.Perform(id, focus ? AccessibilityAction.Focus : AccessibilityAction.Click));
}
