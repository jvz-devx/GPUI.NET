// XInput 2 support (agent L2). Behavior mirrors gpui_linux x11/client.rs: XI2 pointer events (buttons, motion with valuators,
// enter/leave) on every window for all master devices, slave-pointer scroll classes from XIQueryDevice, re-query on hierarchy /
// device changes, emulated wheel buttons skipped when the device scrolls smoothly — not its code. Core-protocol pointer events
// remain the fallback when the server has no XInput 2 (or GPX_X11_XINPUT2=0).
using System.Runtime.Versioning;
using Gpx.Platform.Linux.Input;
using Gpx.Platform.Linux.Interop;

namespace Gpx.Platform.Linux;

/// <summary>A pointer or keyboard device as XIQueryDevice reports it.</summary>
public sealed record XInputDevice(int Id, string Name, int Use, int Attachment, bool Enabled, int Valuators, IReadOnlyList<ScrollAxis> ScrollAxes)
{
    /// <summary>"master pointer", "slave pointer", ...</summary>
    public string UseName => Use switch { 1 => "master pointer", 2 => "master keyboard", 3 => "slave pointer", 4 => "slave keyboard", 5 => "floating slave", _ => "use " + Use };
}

[SupportedOSPlatform("linux")]
internal sealed unsafe class X11XInput2
{
    readonly nint _display;
    public int Opcode { get; }
    public int Major { get; }
    public int Minor { get; }
    public X11ScrollValuators Scroll { get; } = new();
    public IReadOnlyList<XInputDevice> Devices { get; private set; } = [];

    X11XInput2(nint display, int opcode, int major, int minor) { _display = display; Opcode = opcode; Major = major; Minor = minor; }

    /// <summary>Negotiates XInput 2.2 (smooth scrolling needs 2.1). Null + reason when unavailable or disabled.</summary>
    public static X11XInput2? TryCreate(nint display, nint root, out string? reason)
    {
        reason = null;
        if (Environment.GetEnvironmentVariable("GPX_X11_XINPUT2") == "0") { reason = "disabled by GPX_X11_XINPUT2=0"; return null; }
        int opcode, ev, err;
        var name = new Utf8Z("XInputExtension");
        fixed (byte* n = name.Bytes) if (X.XQueryExtension(display, n, &opcode, &ev, &err) == 0) { reason = "server has no XInputExtension"; return null; }
        int major = 2, minor = 2;
        try
        {
            if (XI.XIQueryVersion(display, &major, &minor) != 0 || major < 2) { reason = $"XIQueryVersion: server has XInput {major}.{minor}"; return null; }
        }
        catch (DllNotFoundException e) { reason = "libXi.so.6 not loadable: " + e.Message; return null; }
        var xi = new X11XInput2(display, opcode, major, minor);
        xi.RefreshDevices();
        // Hierarchy and device changes (hot-plug, slave switch) invalidate the scroll axes.
        byte* m = stackalloc byte[4];
        new Span<byte>(m, 4).Clear();
        m[XI.XI_HierarchyChanged >> 3] |= (byte)(1 << (XI.XI_HierarchyChanged & 7));
        m[XI.XI_DeviceChanged >> 3] |= (byte)(1 << (XI.XI_DeviceChanged & 7));
        var mask = new XI.XIEventMask { deviceid = XI.XIAllDevices, mask_len = 4, mask = m };
        XI.XISelectEvents(display, root, &mask, 1);
        return xi;
    }

    /// <summary>Selects XI2 pointer events on a window (all master devices). Core pointer events stop arriving there.</summary>
    public void SelectWindow(nint window)
    {
        byte* m = stackalloc byte[4];
        new Span<byte>(m, 4).Clear();
        foreach (int e in new[] { XI.XI_ButtonPress, XI.XI_ButtonRelease, XI.XI_Motion, XI.XI_Enter, XI.XI_Leave }) m[e >> 3] |= (byte)(1 << (e & 7));
        var mask = new XI.XIEventMask { deviceid = XI.XIAllMasterDevices, mask_len = 4, mask = m };
        XI.XISelectEvents(_display, window, &mask, 1);
    }

    public void RefreshDevices()
    {
        int n;
        byte* info = XI.XIQueryDevice(_display, XI.XIAllDevices, &n);
        var list = new List<XInputDevice>(n);
        if (info != null)
        {
            for (int i = 0; i < n; i++)
            {
                byte* d = info + i * XOff.XIDeviceInfo_size;
                int nc = *(int*)(d + XOff.XIInfo_num_classes);
                byte** classes = *(byte***)(d + XOff.XIInfo_classes);
                var axes = new List<ScrollAxis>();
                int valuators = 0;
                for (int c = 0; c < nc; c++)
                {
                    byte* cl = classes[c];
                    int type = *(int*)(cl + XOff.XIAnyClass_type);
                    if (type == XI.XIValuatorClass) valuators++;
                    else if (type == XI.XIScrollClass)
                        axes.Add(new ScrollAxis(*(int*)(cl + XOff.XIScroll_number), *(double*)(cl + XOff.XIScroll_increment),
                            *(int*)(cl + XOff.XIScroll_scroll_type) == XI.XIScrollTypeHorizontal));
                }
                list.Add(new XInputDevice(*(int*)(d + XOff.XIInfo_deviceid), Utf8Z.Read(*(byte**)(d + XOff.XIInfo_name)) ?? "", *(int*)(d + XOff.XIInfo_use),
                    *(int*)(d + XOff.XIInfo_attachment), *(int*)(d + XOff.XIInfo_enabled) != 0, valuators, axes));
            }
            XI.XIFreeDeviceInfo(info);
        }
        Devices = list;
        Scroll.SetDevices(list.Where(d => d.Use == XI.XISlavePointer).Select(d => (d.Id, d.ScrollAxes)));
    }
}
