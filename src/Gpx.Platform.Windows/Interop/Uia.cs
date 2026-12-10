// UI Automation (provider + the small client subset the tests use), OLE automation and COM helpers. Every constant in UiaIds,
// every LibraryImport and every vtable slot (Vtbl.cs) is checked against Windows.Win32.winmd by scripts/windows/abi-check.
using System.Runtime.InteropServices;

namespace Gpx.Platform.Windows.Interop;

/// <summary>UIA ids and enum values (names as in the Windows SDK; values machine-checked).</summary>
internal static class UiaIds
{
    public const int UiaRootObjectId = -25;
    public const int UiaAppendRuntimeId = 3;
    public const int ProviderOptions_ServerSideProvider = 2;
    public const int NavigateDirection_Parent = 0;
    public const int NavigateDirection_NextSibling = 1;
    public const int NavigateDirection_PreviousSibling = 2;
    public const int NavigateDirection_FirstChild = 3;
    public const int NavigateDirection_LastChild = 4;
    public const int ToggleState_Off = 0;
    public const int ToggleState_On = 1;
    public const int ToggleState_Indeterminate = 2;
    public const int StructureChangeType_ChildrenInvalidated = 2;
    public const int TreeScope_Descendants = 4;
    public const int UIA_E_ELEMENTNOTENABLED = -2147220992;
    public const int UIA_E_ELEMENTNOTAVAILABLE = -2147220991;
    public const int UIA_E_NOTSUPPORTED = -2147220988;
    public const int UIA_InvokePatternId = 10000;
    public const int UIA_ValuePatternId = 10002;
    public const int UIA_TogglePatternId = 10015;
    public const int UIA_StructureChangedEventId = 20002;
    public const int UIA_AutomationPropertyChangedEventId = 20004;
    public const int UIA_AutomationFocusChangedEventId = 20005;
    public const int UIA_Invoke_InvokedEventId = 20009;
    public const int UIA_ControlTypePropertyId = 30003;
    public const int UIA_NamePropertyId = 30005;
    public const int UIA_AcceleratorKeyPropertyId = 30006;
    public const int UIA_HasKeyboardFocusPropertyId = 30008;
    public const int UIA_IsKeyboardFocusablePropertyId = 30009;
    public const int UIA_IsEnabledPropertyId = 30010;
    public const int UIA_AutomationIdPropertyId = 30011;
    public const int UIA_ClassNamePropertyId = 30012;
    public const int UIA_HelpTextPropertyId = 30013;
    public const int UIA_IsControlElementPropertyId = 30016;
    public const int UIA_IsContentElementPropertyId = 30017;
    public const int UIA_IsPasswordPropertyId = 30019;
    public const int UIA_IsOffscreenPropertyId = 30022;
    public const int UIA_FrameworkIdPropertyId = 30024;
    public const int UIA_ValueValuePropertyId = 30045;
    public const int UIA_RangeValuePatternId = 10003;
    public const int UIA_ExpandCollapsePatternId = 10005;
    public const int UIA_SelectionItemPatternId = 10010;
    public const int UIA_RangeValueValuePropertyId = 30047;
    public const int UIA_RangeValueIsReadOnlyPropertyId = 30048;
    public const int UIA_RangeValueMinimumPropertyId = 30049;
    public const int UIA_RangeValueMaximumPropertyId = 30050;
    public const int UIA_RangeValueLargeChangePropertyId = 30051;
    public const int UIA_RangeValueSmallChangePropertyId = 30052;
    public const int UIA_ExpandCollapseExpandCollapseStatePropertyId = 30070;
    public const int UIA_SelectionItemIsSelectedPropertyId = 30079;
    public const int UIA_SelectionItem_ElementSelectedEventId = 20012;
    public const int UIA_SelectionPatternId = 10001;
    public const int UIA_GridPatternId = 10006;
    public const int UIA_GridItemPatternId = 10007;
    public const int UIA_SelectionCanSelectMultiplePropertyId = 30060;
    public const int UIA_SelectionIsSelectionRequiredPropertyId = 30061;
    public const int UIA_GridRowCountPropertyId = 30062;
    public const int UIA_GridColumnCountPropertyId = 30063;
    public const int UIA_GridItemRowPropertyId = 30064;
    public const int UIA_GridItemColumnPropertyId = 30065;
    public const int UIA_GridItemRowSpanPropertyId = 30066;
    public const int UIA_GridItemColumnSpanPropertyId = 30067;
    public const int UIA_GridItemContainingGridPropertyId = 30068;
    public const int UIA_TextPatternId = 10014;
    public const int UIA_TablePatternId = 10012;
    public const int UIA_TableItemPatternId = 10013;
    public const int UIA_TableRowOrColumnMajorPropertyId = 30083;
    public const int RowOrColumnMajor_RowMajor = 0;
    public const int UIA_Text_TextSelectionChangedEventId = 20014;
    public const int UIA_Text_TextChangedEventId = 20015;
    public const int UIA_IsReadOnlyAttributeId = 40015;
    public const int SupportedTextSelection_Single = 1;
    public const int TextPatternRangeEndpoint_Start = 0;
    public const int TextPatternRangeEndpoint_End = 1;
    public const int TextUnit_Character = 0;
    public const int TextUnit_Format = 1;
    public const int TextUnit_Word = 2;
    public const int TextUnit_Line = 3;
    public const int TextUnit_Paragraph = 4;
    public const int TextUnit_Page = 5;
    public const int TextUnit_Document = 6;
    public const int ExpandCollapseState_Collapsed = 0;
    public const int ExpandCollapseState_Expanded = 1;
    public const int UIA_ValueIsReadOnlyPropertyId = 30046;
    public const int UIA_ToggleToggleStatePropertyId = 30086;
    public const int UIA_PositionInSetPropertyId = 30152;
    public const int UIA_SizeOfSetPropertyId = 30153;
    public const int UIA_LevelPropertyId = 30154;
    public const int UIA_IsDialogPropertyId = 30174;
    public const int UIA_ButtonControlTypeId = 50000;
    public const int UIA_CheckBoxControlTypeId = 50002;
    public const int UIA_ComboBoxControlTypeId = 50003;
    public const int UIA_EditControlTypeId = 50004;
    public const int UIA_HyperlinkControlTypeId = 50005;
    public const int UIA_ImageControlTypeId = 50006;
    public const int UIA_ListItemControlTypeId = 50007;
    public const int UIA_ListControlTypeId = 50008;
    public const int UIA_MenuControlTypeId = 50009;
    public const int UIA_MenuBarControlTypeId = 50010;
    public const int UIA_MenuItemControlTypeId = 50011;
    public const int UIA_ProgressBarControlTypeId = 50012;
    public const int UIA_RadioButtonControlTypeId = 50013;
    public const int UIA_SliderControlTypeId = 50015;
    public const int UIA_TabControlTypeId = 50018;
    public const int UIA_TabItemControlTypeId = 50019;
    public const int UIA_TextControlTypeId = 50020;
    public const int UIA_ToolBarControlTypeId = 50021;
    public const int UIA_ToolTipControlTypeId = 50022;
    public const int UIA_CustomControlTypeId = 50025;
    public const int UIA_GroupControlTypeId = 50026;
    public const int UIA_DataGridControlTypeId = 50028;
    public const int UIA_DataItemControlTypeId = 50029;
    public const int UIA_WindowControlTypeId = 50032;
    public const int UIA_PaneControlTypeId = 50033;
    public const int UIA_HeaderItemControlTypeId = 50035;
    public const int UIA_TableControlTypeId = 50036;
}

/// <summary>VARIANT (x64: 24 bytes). Only the members UIA properties need.</summary>
[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct VARIANT
{
    [FieldOffset(0)] public ushort vt;
    [FieldOffset(8)] public int lVal;
    [FieldOffset(8)] public short boolVal;
    [FieldOffset(8)] public double dblVal;
    [FieldOffset(8)] public nint ptr;   // BSTR / IUnknown*

    public const ushort VT_EMPTY = 0, VT_I4 = 3, VT_R8 = 5, VT_BSTR = 8, VT_BOOL = 11, VT_UNKNOWN = 13;
}

internal struct UiaRect { public double left, top, width, height; }

#pragma warning disable CS0649 // UIA passes the point by value (ITextProvider.RangeFromPoint); only native code writes these fields.
internal struct UiaPoint { public double x, y; }
#pragma warning restore CS0649

internal static unsafe partial class UiaCore
{
    [LibraryImport("UIAutomationCore.dll")] public static partial nint UiaReturnRawElementProvider(nint hwnd, nuint wParam, nint lParam, void* el);
    [LibraryImport("UIAutomationCore.dll")] public static partial int UiaHostProviderFromHwnd(nint hwnd, void** provider);
    [LibraryImport("UIAutomationCore.dll")] public static partial int UiaRaiseAutomationEvent(void* provider, int id);
    [LibraryImport("UIAutomationCore.dll")] public static partial int UiaRaiseAutomationPropertyChangedEvent(void* provider, int id, VARIANT oldValue, VARIANT newValue);
    [LibraryImport("UIAutomationCore.dll")] public static partial int UiaRaiseStructureChangedEvent(void* provider, int structureChangeType, int* runtimeId, int runtimeIdLen);
    [LibraryImport("UIAutomationCore.dll")] public static partial int UiaClientsAreListening();
    [LibraryImport("UIAutomationCore.dll")] public static partial int UiaDisconnectProvider(void* provider);
    [LibraryImport("UIAutomationCore.dll")] public static partial int UiaGetReservedNotSupportedValue(void** notSupportedValue);
}

internal static unsafe partial class OleAut32
{
    [LibraryImport("oleaut32.dll")] public static partial nint SysAllocString(char* psz);
    [LibraryImport("oleaut32.dll")] public static partial void SysFreeString(nint bstr);
    [LibraryImport("oleaut32.dll")] public static partial uint SysStringLen(nint bstr);
    [LibraryImport("oleaut32.dll")] public static partial nint SafeArrayCreateVector(ushort vt, int lowerBound, uint elements);
    [LibraryImport("oleaut32.dll")] public static partial int SafeArrayPutElement(nint psa, int* indices, void* value);
    [LibraryImport("oleaut32.dll")] public static partial int SafeArrayDestroy(nint psa);
    [LibraryImport("oleaut32.dll")] public static partial int SafeArrayGetLBound(nint psa, uint dim, int* lowerBound);
    [LibraryImport("oleaut32.dll")] public static partial int SafeArrayGetUBound(nint psa, uint dim, int* upperBound);
    [LibraryImport("oleaut32.dll")] public static partial int SafeArrayGetElement(nint psa, int* indices, void* value);
    [LibraryImport("oleaut32.dll")] public static partial int VariantClear(VARIANT* v);

    public static nint Bstr(string s) { fixed (char* p = s) return SysAllocString(p); }
    public static string? FromBstr(nint b) => b == 0 ? null : new string((char*)b, 0, (int)SysStringLen(b));
}

internal static unsafe partial class Ole32
{
    [LibraryImport("ole32.dll")] public static partial int CoInitializeEx(void* reserved, uint coInit);
    [LibraryImport("ole32.dll")] public static partial void CoUninitialize();
    [LibraryImport("ole32.dll")] public static partial int CoCreateInstance(Guid* clsid, void* outer, uint clsContext, Guid* iid, void** ppv);
    public const uint COINIT_MULTITHREADED = 0, CLSCTX_INPROC_SERVER = 1;
    /// <summary>CLSID_CUIAutomation (the UIA client object; UIAutomationClient.h).</summary>
    public static readonly Guid CLSID_CUIAutomation = new("ff48dba4-60ef-4201-aa87-54103eef594e");
}

/// <summary>UIA client calls used by the in-process accessibility tests (a client walking our own provider tree, the way
/// Narrator or Accessibility Insights would, from a background MTA thread).</summary>
internal static unsafe class UiaClient
{
    static nint* V(void* p) => *(nint**)p;
    public static int ElementFromHandle(Unk* uia, nint hwnd, Unk** el)
        => ((delegate* unmanaged[Stdcall]<Unk*, nint, Unk**, int>)V(uia)[Vt.IUIAutomation.ElementFromHandle])(uia, hwnd, el);
    public static int CreateTrueCondition(Unk* uia, Unk** cond)
        => ((delegate* unmanaged[Stdcall]<Unk*, Unk**, int>)V(uia)[Vt.IUIAutomation.CreateTrueCondition])(uia, cond);
    public static int FindAll(Unk* el, int scope, Unk* cond, Unk** found)
        => ((delegate* unmanaged[Stdcall]<Unk*, int, Unk*, Unk**, int>)V(el)[Vt.IUIAutomationElement.FindAll])(el, scope, cond, found);
    public static int GetCurrentPattern(Unk* el, int patternId, Unk** pattern)
        => ((delegate* unmanaged[Stdcall]<Unk*, int, Unk**, int>)V(el)[Vt.IUIAutomationElement.GetCurrentPattern])(el, patternId, pattern);
    public static int SetFocus(Unk* el)
        => ((delegate* unmanaged[Stdcall]<Unk*, int>)V(el)[Vt.IUIAutomationElement.SetFocus])(el);
    public static int get_CurrentControlType(Unk* el, int* type)
        => ((delegate* unmanaged[Stdcall]<Unk*, int*, int>)V(el)[Vt.IUIAutomationElement.get_CurrentControlType])(el, type);
    public static int get_CurrentName(Unk* el, nint* bstr)
        => ((delegate* unmanaged[Stdcall]<Unk*, nint*, int>)V(el)[Vt.IUIAutomationElement.get_CurrentName])(el, bstr);
    public static int get_CurrentAutomationId(Unk* el, nint* bstr)
        => ((delegate* unmanaged[Stdcall]<Unk*, nint*, int>)V(el)[Vt.IUIAutomationElement.get_CurrentAutomationId])(el, bstr);
    public static int get_CurrentIsEnabled(Unk* el, int* enabled)
        => ((delegate* unmanaged[Stdcall]<Unk*, int*, int>)V(el)[Vt.IUIAutomationElement.get_CurrentIsEnabled])(el, enabled);
    public static int get_CurrentHasKeyboardFocus(Unk* el, int* focused)
        => ((delegate* unmanaged[Stdcall]<Unk*, int*, int>)V(el)[Vt.IUIAutomationElement.get_CurrentHasKeyboardFocus])(el, focused);
    public static int get_Length(Unk* arr, int* length)
        => ((delegate* unmanaged[Stdcall]<Unk*, int*, int>)V(arr)[Vt.IUIAutomationElementArray.get_Length])(arr, length);
    public static int GetElement(Unk* arr, int index, Unk** el)
        => ((delegate* unmanaged[Stdcall]<Unk*, int, Unk**, int>)V(arr)[Vt.IUIAutomationElementArray.GetElement])(arr, index, el);
    public static int Invoke(Unk* pattern)
        => ((delegate* unmanaged[Stdcall]<Unk*, int>)V(pattern)[Vt.IUIAutomationInvokePattern.Invoke])(pattern);
    public static int Toggle(Unk* pattern)
        => ((delegate* unmanaged[Stdcall]<Unk*, int>)V(pattern)[Vt.IUIAutomationTogglePattern.Toggle])(pattern);
    public static int get_CurrentToggleState(Unk* pattern, int* state)
        => ((delegate* unmanaged[Stdcall]<Unk*, int*, int>)V(pattern)[Vt.IUIAutomationTogglePattern.get_CurrentToggleState])(pattern, state);
    public static int get_CurrentValue(Unk* pattern, nint* bstr)
        => ((delegate* unmanaged[Stdcall]<Unk*, nint*, int>)V(pattern)[Vt.IUIAutomationValuePattern.get_CurrentValue])(pattern, bstr);
}
