// Common Item Dialog (IFileOpenDialog / IFileSaveDialog) declarations for PromptForPaths / PromptForNewPath.
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Gpx.Platform.Windows.Interop;

[SupportedOSPlatform("windows")]
internal static unsafe partial class FD
{
    public static readonly Guid CLSID_FileOpenDialog = new("dc1c5a9c-e88a-4dde-a5a1-60f82a20aef7");
    public static readonly Guid CLSID_FileSaveDialog = new("c0b4e2f3-ba21-4773-8dba-335ec946eb8b");
    public const uint FOS_OVERWRITEPROMPT = 0x2, FOS_PICKFOLDERS = 0x20, FOS_FORCEFILESYSTEM = 0x40, FOS_ALLOWMULTISELECT = 0x200,
        FOS_PATHMUSTEXIST = 0x800, FOS_FILEMUSTEXIST = 0x1000;
    public const uint SIGDN_FILESYSPATH = 0x80058000;
    public const uint CLSCTX_INPROC_SERVER = 0x1;
    public const uint COINIT_APARTMENTTHREADED = 0x2;
    /// <summary>HRESULT_FROM_WIN32(ERROR_CANCELLED): the user closed the dialog.</summary>
    public const int HR_CANCELLED = unchecked((int)0x800704C7);

    [LibraryImport("shell32.dll")] public static partial int SHCreateItemFromParsingName(char* path, void* bindCtx, Guid* riid, void** item);
    [LibraryImport("ole32.dll")] public static partial void CoTaskMemFree(void* p);

    static void** V(void* p) => *(void***)p;
    // IModalWindow / IFileDialog / IFileOpenDialog
    public static int Show(Unk* d, nint owner) => ((delegate* unmanaged[Stdcall]<Unk*, nint, int>)V(d)[Vt.IModalWindow.Show])(d, owner);
    public static int SetOptions(Unk* d, uint fos) => ((delegate* unmanaged[Stdcall]<Unk*, uint, int>)V(d)[Vt.IFileDialog.SetOptions])(d, fos);
    public static int GetOptions(Unk* d, uint* fos) => ((delegate* unmanaged[Stdcall]<Unk*, uint*, int>)V(d)[Vt.IFileDialog.GetOptions])(d, fos);
    public static int SetFolder(Unk* d, Unk* item) => ((delegate* unmanaged[Stdcall]<Unk*, Unk*, int>)V(d)[Vt.IFileDialog.SetFolder])(d, item);
    public static int SetFileName(Unk* d, char* name) => ((delegate* unmanaged[Stdcall]<Unk*, char*, int>)V(d)[Vt.IFileDialog.SetFileName])(d, name);
    public static int SetOkButtonLabel(Unk* d, char* label) => ((delegate* unmanaged[Stdcall]<Unk*, char*, int>)V(d)[Vt.IFileDialog.SetOkButtonLabel])(d, label);
    public static int GetResult(Unk* d, Unk** item) => ((delegate* unmanaged[Stdcall]<Unk*, Unk**, int>)V(d)[Vt.IFileDialog.GetResult])(d, item);
    public static int GetResults(Unk* d, Unk** items) => ((delegate* unmanaged[Stdcall]<Unk*, Unk**, int>)V(d)[Vt.IFileOpenDialog.GetResults])(d, items);
    // IShellItemArray / IShellItem
    public static int GetCount(Unk* a, uint* n) => ((delegate* unmanaged[Stdcall]<Unk*, uint*, int>)V(a)[Vt.IShellItemArray.GetCount])(a, n);
    public static int GetItemAt(Unk* a, uint i, Unk** item) => ((delegate* unmanaged[Stdcall]<Unk*, uint, Unk**, int>)V(a)[Vt.IShellItemArray.GetItemAt])(a, i, item);
    public static int GetDisplayName(Unk* item, uint sigdn, char** name) => ((delegate* unmanaged[Stdcall]<Unk*, uint, char**, int>)V(item)[Vt.IShellItem.GetDisplayName])(item, sigdn, name);

    /// <summary>File-system path of a shell item (null for virtual items).</summary>
    public static string? PathOf(Unk* item)
    {
        char* s = null;
        if (GetDisplayName(item, SIGDN_FILESYSPATH, &s) < 0 || s == null) return null;
        try { return new string(s); }
        finally { CoTaskMemFree(s); }
    }
}
