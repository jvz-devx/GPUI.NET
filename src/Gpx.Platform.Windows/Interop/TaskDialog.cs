// Task dialogs (comctl32 v6 TaskDialogIndirect) for IPlatformWindow.Prompt, and the activation context that makes comctl32 v6
// loadable in a process whose executable has no Common-Controls 6 manifest. Struct layouts and P/Invoke parameter counts are checked
// by scripts/windows/abi-check (TASKDIALOGCONFIG and TASKDIALOG_BUTTON are 1-byte packed in CommCtrl.h on every architecture).
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Gpx.Platform.Windows.Interop;

/// <summary>TASKDIALOG_BUTTON (packed, 12 bytes on x64).</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal unsafe struct TASKDIALOG_BUTTON { public int nButtonID; public char* pszButtonText; }

/// <summary>TASKDIALOGCONFIG (packed, 160 bytes on x64). The two icon unions are plain pointers here (MAKEINTRESOURCE ids).</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal unsafe struct TASKDIALOGCONFIG
{
    public uint cbSize;
    public nint hwndParent, hInstance;
    public int dwFlags, dwCommonButtons;
    public char* pszWindowTitle;
    public nint pszMainIcon;
    public char* pszMainInstruction, pszContent;
    public uint cButtons;
    public TASKDIALOG_BUTTON* pButtons;
    public int nDefaultButton;
    public uint cRadioButtons;
    public TASKDIALOG_BUTTON* pRadioButtons;
    public int nDefaultRadioButton;
    public char* pszVerificationText, pszExpandedInformation, pszExpandedControlText, pszCollapsedControlText;
    public nint pszFooterIcon;
    public char* pszFooter;
    public nint pfCallback, lpCallbackData;
    public uint cxWidth;
}

/// <summary>ACTCTXW (56 bytes on x64).</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ACTCTXW
{
    public uint cbSize, dwFlags;
    public char* lpSource;
    public ushort wProcessorArchitecture, wLangId;
    public char* lpAssemblyDirectory, lpResourceName, lpApplicationName;
    public nint hModule;
}

[SupportedOSPlatform("windows")]
internal static unsafe partial class TaskDialogApi
{
    public const int TDF_ALLOW_DIALOG_CANCELLATION = 0x0008, TDF_POSITION_RELATIVE_TO_WINDOW = 0x1000;
    public const uint TDN_CREATED = 0, TDN_BUTTON_CLICKED = 2, TDN_DESTROYED = 5;
    public const uint TDM_CLICK_BUTTON = 0x0400 + 102; // WM_USER + 102
    public const int IDOK = 1, IDCANCEL = 2;
    // MAKEINTRESOURCEW(-1/-2/-3): the stock warning, error and information icons
    public const nint TD_WARNING_ICON = 0xFFFF, TD_ERROR_ICON = 0xFFFE, TD_INFORMATION_ICON = 0xFFFD;
    public const uint ACTCTX_FLAG_ASSEMBLY_DIRECTORY_VALID = 0x004, ACTCTX_FLAG_RESOURCE_NAME_VALID = 0x008;

    [LibraryImport("kernel32.dll", SetLastError = true)] public static partial nint CreateActCtxW(ACTCTXW* actCtx);
    [LibraryImport("kernel32.dll", SetLastError = true)] public static partial int ActivateActCtx(nint actCtx, nuint* cookie);
    [LibraryImport("kernel32.dll", SetLastError = true)] public static partial int DeactivateActCtx(uint flags, nuint cookie);
    [LibraryImport("kernel32.dll")] public static partial void ReleaseActCtx(nint actCtx);
    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)] public static partial nint LoadLibraryW(string fileName);
}
