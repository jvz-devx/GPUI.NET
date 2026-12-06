// In-process UI Automation summary for the self-test JSON: a real UIA client (CUIAutomation, UIAutomationCore) on a background MTA
// thread of this process walks the window's provider tree (ElementFromHandle -> FindAll descendants) and records control types and
// names. The UI thread keeps pumping messages while it runs (the caller awaits). Labelled "in-process": this is what a UIA client
// sees, not proof that Narrator speaks it. Lane W3: uses its own minimal COM client (UiaClientInterop below, public Win32 ABI) instead
// of Gpx.Platform.Windows internals, so the product needs no InternalsVisibleTo for this sample.
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;

namespace WorkbenchExample;

[SupportedOSPlatform("windows")]
sealed class UiaSummary
{
    public int Elements;
    public string? Error;
    public double Ms;
    public readonly Dictionary<string, int> ByType = new();
    public readonly List<string> Items = [];

    static string TypeName(int id) => id switch
    {
        50000 => "Button", 50002 => "CheckBox", 50003 => "ComboBox", 50004 => "Edit", 50005 => "Hyperlink", 50006 => "Image",
        50007 => "ListItem", 50008 => "List", 50009 => "Menu", 50010 => "MenuBar", 50011 => "MenuItem", 50012 => "ProgressBar",
        50013 => "RadioButton", 50015 => "Slider", 50018 => "Tab", 50019 => "TabItem", 50020 => "Text", 50021 => "ToolBar",
        50022 => "ToolTip", 50025 => "Custom", 50026 => "Group", 50028 => "DataGrid", 50029 => "DataItem", 50032 => "Window",
        50033 => "Pane", 50035 => "HeaderItem", 50036 => "Table", _ => id.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };

    public string TypeSummary() => string.Join(", ", ByType.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + "=" + kv.Value));

    public static async Task<UiaSummary> Collect(nint hwnd, TimeSpan timeout)
    {
        var result = new UiaSummary();
        var tcs = new TaskCompletionSource<UiaSummary>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var t = new Thread(() =>
        {
            try { Walk(hwnd, result); }
            catch (Exception e) { result.Error = e.GetType().Name + ": " + e.Message; }
            finally { result.Ms = sw.Elapsed.TotalMilliseconds; tcs.TrySetResult(result); }
        }) { IsBackground = true, Name = "gpx-diag-uia-client" };
        t.Start();
        // Awaiting here keeps the UI thread free to pump the WM_GETOBJECT / provider calls the client thread makes.
        var first = await Task.WhenAny(tcs.Task, Task.Delay(timeout));
        if (first == tcs.Task) return tcs.Task.Result;
        return new UiaSummary { Error = $"UIA client did not finish within {timeout.TotalSeconds:F0} s (thread left running in the background)" };
    }

    static unsafe void Walk(nint hwnd, UiaSummary result)
    {
        void* uia = null, root = null, cond = null, all = null;
        bool init = false;
        try
        {
            Hr(UiaClientInterop.CoInitializeEx(null, UiaClientInterop.COINIT_MULTITHREADED), "CoInitializeEx");
            init = true;
            var clsid = UiaClientInterop.CLSID_CUIAutomation; var iid = UiaClientInterop.IID_IUIAutomation;
            Hr(UiaClientInterop.CoCreateInstance(&clsid, null, UiaClientInterop.CLSCTX_INPROC_SERVER, &iid, &uia), "CoCreateInstance(CUIAutomation)");
            Hr(UiaClientInterop.ElementFromHandle(uia, hwnd, &root), "ElementFromHandle");
            Hr(UiaClientInterop.CreateTrueCondition(uia, &cond), "CreateTrueCondition");
            Hr(UiaClientInterop.FindAll(root, UiaClientInterop.TreeScope_Descendants, cond, &all), "FindAll");
            int n = 0;
            Hr(UiaClientInterop.GetLength(all, &n), "get_Length");
            result.Elements = n;
            for (int i = 0; i < n && i < 2000; i++)
            {
                void* el = null;
                if (UiaClientInterop.GetElement(all, i, &el) < 0 || el == null) continue;
                int type = 0; nint name = 0, aid = 0;
                UiaClientInterop.GetCurrentControlType(el, &type);
                UiaClientInterop.GetCurrentName(el, &name);
                UiaClientInterop.GetCurrentAutomationId(el, &aid);
                var s = UiaClientInterop.TakeBstr(name); var a = UiaClientInterop.TakeBstr(aid);
                var tn = TypeName(type);
                result.ByType[tn] = result.ByType.GetValueOrDefault(tn) + 1;
                if (result.Items.Count < 150) result.Items.Add(tn + ":" + (s.Length > 60 ? s[..60] + "…" : s) + (a.Length > 0 ? " #" + a : ""));
                UiaClientInterop.Release(el);
            }
        }
        finally
        {
            UiaClientInterop.Release(all); UiaClientInterop.Release(cond); UiaClientInterop.Release(root); UiaClientInterop.Release(uia);
            if (init) UiaClientInterop.CoUninitialize();
        }
    }

    static void Hr(int hr, string what) { if (hr < 0) throw new InvalidOperationException($"{what} failed: HRESULT 0x{hr:X8}"); }

    public string Json(int firstPassElements)
    {
        using var ms = new MemoryStream();
        using (var j = new Utf8JsonWriter(ms))
        {
            j.WriteStartObject();
            j.WriteString("label", "in-process UIA client (CUIAutomation on an MTA thread of the app itself); not Narrator, not an out-of-process client");
            j.WriteNumber("first_pass_elements", firstPassElements);
            j.WriteNumber("elements", Elements);
            j.WriteNumber("ms", Math.Round(Ms, 1));
            j.WriteString("error", Error);
            j.WriteStartObject("by_control_type");
            foreach (var kv in ByType.OrderByDescending(kv => kv.Value)) j.WriteNumber(kv.Key, kv.Value);
            j.WriteEndObject();
            j.WriteStartArray("first_items");
            foreach (var s in Items) j.WriteStringValue(s);
            j.WriteEndArray();
            j.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }
}

/// <summary>The few UIAutomationClient.h calls UiaSummary makes (vtable slots of IUIAutomation, IUIAutomationElement and
/// IUIAutomationElementArray as declared in the Windows SDK header; the same slots Gpx.Platform.Windows' ABI-checked Vtbl.cs uses).</summary>
[SupportedOSPlatform("windows")]
static unsafe partial class UiaClientInterop
{
    public const uint COINIT_MULTITHREADED = 0, CLSCTX_INPROC_SERVER = 1;
    public const int TreeScope_Descendants = 4;
    public static readonly Guid CLSID_CUIAutomation = new("ff48dba4-60ef-4201-aa87-54103eef594e");
    public static readonly Guid IID_IUIAutomation = new("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee");

    [LibraryImport("ole32.dll")] public static partial int CoInitializeEx(void* reserved, uint coInit);
    [LibraryImport("ole32.dll")] public static partial void CoUninitialize();
    [LibraryImport("ole32.dll")] public static partial int CoCreateInstance(Guid* clsid, void* outer, uint context, Guid* iid, void** ppv);
    [LibraryImport("oleaut32.dll")] public static partial void SysFreeString(nint bstr);

    static nint* V(void* p) => *(nint**)p;
    public static int ElementFromHandle(void* uia, nint hwnd, void** el) => ((delegate* unmanaged[Stdcall]<void*, nint, void**, int>)V(uia)[6])(uia, hwnd, el);
    public static int CreateTrueCondition(void* uia, void** cond) => ((delegate* unmanaged[Stdcall]<void*, void**, int>)V(uia)[21])(uia, cond);
    public static int FindAll(void* el, int scope, void* cond, void** found) => ((delegate* unmanaged[Stdcall]<void*, int, void*, void**, int>)V(el)[6])(el, scope, cond, found);
    public static int GetCurrentControlType(void* el, int* type) => ((delegate* unmanaged[Stdcall]<void*, int*, int>)V(el)[21])(el, type);
    public static int GetCurrentName(void* el, nint* bstr) => ((delegate* unmanaged[Stdcall]<void*, nint*, int>)V(el)[23])(el, bstr);
    public static int GetCurrentAutomationId(void* el, nint* bstr) => ((delegate* unmanaged[Stdcall]<void*, nint*, int>)V(el)[29])(el, bstr);
    public static int GetLength(void* arr, int* length) => ((delegate* unmanaged[Stdcall]<void*, int*, int>)V(arr)[3])(arr, length);
    public static int GetElement(void* arr, int index, void** el) => ((delegate* unmanaged[Stdcall]<void*, int, void**, int>)V(arr)[4])(arr, index, el);
    public static void Release(void* p) { if (p != null) ((delegate* unmanaged[Stdcall]<void*, uint>)V(p)[2])(p); }

    /// <summary>The BSTR's text ("" for null), then frees it.</summary>
    public static string TakeBstr(nint bstr)
    {
        if (bstr == 0) return "";
        var s = Marshal.PtrToStringUni(bstr, *(int*)(bstr - 4) / 2);
        SysFreeString(bstr);
        return s;
    }
}
