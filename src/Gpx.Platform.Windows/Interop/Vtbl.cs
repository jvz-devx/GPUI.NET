// Vtable slot numbers (IUnknown = 0..2) and IIDs of every COM method/interface this backend calls.
// Format is machine-checked: scripts/windows/abi-check reads "static class <Interface> { public const int <Method> = <slot>; }"
// and "IID_<Interface> = new(\"<guid>\")" from this file and compares them with Microsoft.Windows.SDK.Win32Metadata.
// One class per interface, its slots in order (wrapped at 140 columns). Results: results/windows/abi-check.json.
namespace Gpx.Platform.Windows.Interop;

internal static class Iid
{
    public static readonly Guid IID_IUnknown = new("00000000-0000-0000-c000-000000000046");
    public static readonly Guid IID_IDXGIDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    public static readonly Guid IID_IDXGIAdapter1 = new("29038f61-3839-4626-91fd-086879011a05");
    public static readonly Guid IID_IDXGIFactory2 = new("50c83a1c-e072-4c48-87b0-3630fa36a6d0");
    public static readonly Guid IID_IDXGISwapChain1 = new("790a45f7-0d42-4876-983a-0a55cfe6f4aa");
    public static readonly Guid IID_IDCompositionDevice = new("c37ea93a-e7aa-450d-b16f-9746cb0407f3");
    public static readonly Guid IID_ID3D11DeviceContext1 = new("bb2c6faa-b5fb-4082-8e6b-388b8cfa90e1");
    public static readonly Guid IID_ID3D11Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    public static readonly Guid IID_IDWriteFactory = new("b859ee5a-d838-4b5b-a2e8-1adc7d93db48");
    public static readonly Guid IID_IDWriteFactory2 = new("0439fc60-ca44-4994-8dee-3a9af7b732ec");
    public static readonly Guid IID_IDWriteFactory3 = new("9a1b41c3-d3bb-466a-87fc-fe67556a3b65");
    public static readonly Guid IID_IDWriteFactory5 = new("958db99a-be2a-4f09-af7d-65189803d1d3");
    public static readonly Guid IID_IDWritePixelSnapping = new("eaf3a2da-ecf4-4d24-b644-b34f6842024b");
    public static readonly Guid IID_IDWriteTextRenderer = new("ef8a8135-5cc6-45fe-8825-c5a0724eb819");
    public static readonly Guid IID_IDWriteFontFace2 = new("d8b768ff-64bc-4e66-982b-ec8e87f693f7");
    public static readonly Guid IID_IDWriteTextLayout2 = new("1093c18f-8d5e-43f0-b064-0917311b525e");
    public static readonly Guid IID_IFileOpenDialog = new("d57c7288-d4ad-4768-be02-9d969532d960");
    public static readonly Guid IID_IFileSaveDialog = new("84bccd23-5fde-4cdb-aea4-af64b83d78ab");
    public static readonly Guid IID_IShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
    public static readonly Guid IID_IDropTarget = new("00000122-0000-0000-c000-000000000046");
    public static readonly Guid IID_IDataObject = new("0000010e-0000-0000-c000-000000000046");
    public static readonly Guid IID_IDropTargetHelper = new("4657278b-411b-11d2-839a-00c04fd918d0");
    // UI Automation provider interfaces we implement, and client interfaces the tests call.
    public static readonly Guid IID_IRawElementProviderSimple = new("d6dd68d1-86fd-4332-8666-9abedea2d24c");
    public static readonly Guid IID_IRawElementProviderFragment = new("f7063da8-8359-439c-9297-bbc5299a7d87");
    public static readonly Guid IID_IRawElementProviderFragmentRoot = new("620ce2a5-ab8f-40a9-86cb-de3c75599b58");
    public static readonly Guid IID_IInvokeProvider = new("54fcb24b-e18e-47a2-b4d3-eccbe77599a2");
    public static readonly Guid IID_IToggleProvider = new("56d00bd0-c4f4-433c-a836-1a52a57e0892");
    public static readonly Guid IID_IValueProvider = new("c7935180-6fb3-4201-b174-7df73adbf64a");
    public static readonly Guid IID_IRangeValueProvider = new("36dc7aef-33e6-4691-afe1-2be7274b3d33");
    public static readonly Guid IID_IExpandCollapseProvider = new("d847d3a5-cab0-4a98-8c32-ecb45c59ad24");
    public static readonly Guid IID_ISelectionItemProvider = new("2acad808-b2d4-452d-a407-91ff1ad167b2");
    public static readonly Guid IID_ISelectionProvider = new("fb8b03af-3bdf-48d4-bd36-1a65793be168");
    public static readonly Guid IID_IGridProvider = new("b17d6187-0907-464b-a168-0ef17a1572b1");
    public static readonly Guid IID_IGridItemProvider = new("d02541f1-fb81-4d64-ae32-f520f8a6dbd1");
    public static readonly Guid IID_ITextProvider = new("3589c92c-63f3-4367-99bb-ada653b77cf2");
    public static readonly Guid IID_ITextRangeProvider = new("5347ad7b-c355-46f8-aff5-909033582f63");
    public static readonly Guid IID_ITableProvider = new("9c860395-97b3-490a-b52a-858cc22af166");
    public static readonly Guid IID_ITableItemProvider = new("b9734fa6-771f-4d78-9c90-2517999349cd");
    public static readonly Guid IID_IPropertyStore = new("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99");
    public static readonly Guid IID_IWICImagingFactory = new("ec5ec8a9-c395-4314-9c77-54d7a935ff70");
    public static readonly Guid IID_ID2D1Factory1 = new("bb12d362-daee-4b9a-aa1d-14ba401cfa1f");
    public static readonly Guid IID_ID2D1DeviceContext5 = new("7836d248-68cc-4df6-b9e8-de991bf62eb7");
    public static readonly Guid IID_IUIAutomation = new("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee");
}

internal static class Vt
{
    public static class IDXGIDevice { public const int GetAdapter = 7; }
    public static class IDXGIAdapter { public const int GetParent = 6; }
    public static class IDXGIAdapter1 { public const int GetDesc1 = 10; }
    public static class IDXGIFactory2 { public const int MakeWindowAssociation = 8; public const int CreateSwapChainForHwnd = 15;
        public const int CreateSwapChainForComposition = 24; }
    public static class IDXGISwapChain { public const int Present = 8; public const int GetBuffer = 9;
        public const int ResizeBuffers = 13; }
    public static class IDXGISwapChain1 { public const int GetDesc1 = 18; public const int Present1 = 22; }
    public static class IDCompositionDevice { public const int Commit = 3; public const int CreateTargetForHwnd = 6;
        public const int CreateVisual = 7; }
    public static class IDCompositionTarget { public const int SetRoot = 3; }
    public static class IDCompositionVisual { public const int SetContent = 15; }
    public static class ID3D11Device { public const int CreateBuffer = 3; public const int CreateTexture2D = 5;
        public const int CreateShaderResourceView = 7; public const int CreateRenderTargetView = 9;
        public const int CreateVertexShader = 12; public const int CreatePixelShader = 15; public const int CreateBlendState = 20;
        public const int CreateRasterizerState = 22; public const int CreateSamplerState = 23; public const int CheckFeatureSupport = 33;
        public const int GetDeviceRemovedReason = 39; }
    public static class ID3D11DeviceContext { public const int VSSetConstantBuffers = 7; public const int PSSetShaderResources = 8;
        public const int PSSetShader = 9; public const int PSSetSamplers = 10; public const int VSSetShader = 11;
        public const int Map = 14; public const int Unmap = 15; public const int IASetInputLayout = 17; public const int DrawInstanced = 21;
        public const int IASetPrimitiveTopology = 24; public const int VSSetShaderResources = 25;
        public const int OMSetRenderTargets = 33; public const int OMSetBlendState = 35; public const int RSSetState = 43;
        public const int RSSetViewports = 44; public const int RSSetScissorRects = 45; public const int CopySubresourceRegion = 46;
        public const int CopyResource = 47;
        public const int UpdateSubresource = 48; public const int ClearRenderTargetView = 50; public const int ClearState = 110;
        public const int Flush = 111; }
    public static class ID3D11DeviceContext1 { public const int ClearView = 132; }
    public static class IRawElementProviderSimple { public const int get_ProviderOptions = 3; public const int GetPatternProvider = 4;
        public const int GetPropertyValue = 5; public const int get_HostRawElementProvider = 6; }
    public static class IRawElementProviderFragment { public const int Navigate = 3; public const int GetRuntimeId = 4;
        public const int get_BoundingRectangle = 5; public const int GetEmbeddedFragmentRoots = 6; public const int SetFocus = 7;
        public const int get_FragmentRoot = 8; }
    public static class IRawElementProviderFragmentRoot { public const int ElementProviderFromPoint = 3; public const int GetFocus = 4; }
    public static class IInvokeProvider { public const int Invoke = 3; }
    public static class IToggleProvider { public const int Toggle = 3; public const int get_ToggleState = 4; }
    public static class IValueProvider { public const int SetValue = 3; public const int get_Value = 4;
        public const int get_IsReadOnly = 5; }
    public static class IRangeValueProvider { public const int SetValue = 3; public const int get_Value = 4;
        public const int get_IsReadOnly = 5; public const int get_Maximum = 6; public const int get_Minimum = 7;
        public const int get_LargeChange = 8; public const int get_SmallChange = 9; }
    public static class IExpandCollapseProvider { public const int Expand = 3; public const int Collapse = 4;
        public const int get_ExpandCollapseState = 5; }
    public static class ISelectionItemProvider { public const int Select = 3; public const int AddToSelection = 4;
        public const int RemoveFromSelection = 5; public const int get_IsSelected = 6; public const int get_SelectionContainer = 7; }
    public static class ISelectionProvider { public const int GetSelection = 3; public const int get_CanSelectMultiple = 4;
        public const int get_IsSelectionRequired = 5; }
    public static class IGridProvider { public const int GetItem = 3; public const int get_RowCount = 4;
        public const int get_ColumnCount = 5; }
    public static class IGridItemProvider { public const int get_Row = 3; public const int get_Column = 4;
        public const int get_RowSpan = 5; public const int get_ColumnSpan = 6; public const int get_ContainingGrid = 7; }
    public static class ITextProvider { public const int GetSelection = 3; public const int GetVisibleRanges = 4;
        public const int RangeFromChild = 5; public const int RangeFromPoint = 6; public const int get_DocumentRange = 7;
        public const int get_SupportedTextSelection = 8; }
    public static class ITextRangeProvider { public const int Clone = 3; public const int Compare = 4;
        public const int CompareEndpoints = 5; public const int ExpandToEnclosingUnit = 6; public const int FindAttribute = 7;
        public const int FindText = 8; public const int GetAttributeValue = 9; public const int GetBoundingRectangles = 10;
        public const int GetEnclosingElement = 11; public const int GetText = 12; public const int Move = 13;
        public const int MoveEndpointByUnit = 14; public const int MoveEndpointByRange = 15; public const int Select = 16;
        public const int AddToSelection = 17; public const int RemoveFromSelection = 18; public const int ScrollIntoView = 19;
        public const int GetChildren = 20; }
    public static class ITableProvider { public const int GetRowHeaders = 3; public const int GetColumnHeaders = 4;
        public const int get_RowOrColumnMajor = 5; }
    public static class ITableItemProvider { public const int GetRowHeaderItems = 3; public const int GetColumnHeaderItems = 4; }
    public static class IPropertyStore { public const int GetValue = 5; public const int SetValue = 6; public const int Commit = 7; }
    public static class ID2D1Factory1 { public const int CreateWicBitmapRenderTarget = 13; }
    public static class ID2D1RenderTarget { public const int SetTransform = 30; public const int Clear = 47;
        public const int BeginDraw = 48; public const int EndDraw = 49; }
    public static class ID2D1DeviceContext5 { public const int CreateSvgDocument = 115; public const int DrawSvgDocument = 116; }
    public static class IWICImagingFactory { public const int CreateDecoderFromStream = 4; public const int CreateFormatConverter = 10;
        public const int CreateStream = 14; public const int CreateBitmap = 17; }
    public static class IWICStream { public const int InitializeFromMemory = 16; }
    public static class IWICBitmapDecoder { public const int GetContainerFormat = 5; public const int GetMetadataQueryReader = 8;
        public const int GetFrameCount = 12; public const int GetFrame = 13; }
    public static class IWICBitmapSource { public const int GetSize = 3; public const int CopyPixels = 7; }
    public static class IWICBitmapFrameDecode { public const int GetMetadataQueryReader = 8; }
    public static class IWICFormatConverter { public const int Initialize = 8; }
    public static class IWICMetadataQueryReader { public const int GetMetadataByName = 5; }
    public static class IUIAutomation { public const int ElementFromHandle = 6; public const int CreateTrueCondition = 21; }
    public static class IUIAutomationElement { public const int SetFocus = 3; public const int FindAll = 6;
        public const int GetCurrentPattern = 16; public const int get_CurrentControlType = 21; public const int get_CurrentName = 23;
        public const int get_CurrentHasKeyboardFocus = 26; public const int get_CurrentIsEnabled = 28;
        public const int get_CurrentAutomationId = 29; }
    public static class IUIAutomationElementArray { public const int get_Length = 3; public const int GetElement = 4; }
    public static class IUIAutomationInvokePattern { public const int Invoke = 3; }
    public static class IUIAutomationTogglePattern { public const int Toggle = 3; public const int get_CurrentToggleState = 4; }
    public static class IUIAutomationValuePattern { public const int get_CurrentValue = 4; }
    public static class IDWriteFactory { public const int GetSystemFontCollection = 3; public const int RegisterFontFileLoader = 13;
        public const int UnregisterFontFileLoader = 14; public const int CreateTextFormat = 15; public const int CreateTypography = 16;
        public const int CreateTextLayout = 18; }
    public static class IDWriteFactory3 { public const int CreateFontCollectionFromFontSet = 37; }
    public static class IDWriteFactory5 { public const int CreateFontSetBuilder = 43; public const int CreateInMemoryFontFileLoader = 44; }
    public static class IDWriteInMemoryFontFileLoader { public const int CreateInMemoryFontFileReference = 4; }
    public static class IDWriteFontSetBuilder { public const int CreateFontSet = 6; }
    public static class IDWriteFontSetBuilder1 { public const int AddFontFile = 7; }
    public static class IDWriteFactory2 { public const int GetSystemFontFallback = 26; public const int CreateFontFallbackBuilder = 27;
        public const int TranslateColorGlyphRun = 28; public const int CreateGlyphRunAnalysis = 30; }
    public static class IDWriteFontCollection { public const int GetFontFamilyCount = 3; public const int GetFontFamily = 4;
        public const int FindFamilyName = 5; public const int GetFontFromFontFace = 6; }
    public static class IDWriteFontFamily { public const int GetFamilyNames = 6; public const int GetFirstMatchingFont = 7; }
    public static class IDWriteFont { public const int GetFontFamily = 3; public const int GetWeight = 4; public const int GetStyle = 6;
        public const int CreateFontFace = 13; }
    public static class IDWriteLocalizedStrings { public const int FindLocaleName = 4; public const int GetStringLength = 7;
        public const int GetString = 8; }
    public static class IDWriteFontFace { public const int GetMetrics = 8; public const int GetDesignGlyphMetrics = 10;
        public const int GetGlyphIndices = 11; }
    public static class IDWriteFontFace2 { public const int IsColorFont = 30; }
    public static class IDWriteTextFormat { public const int SetWordWrapping = 5; }
    public static class IDWriteTextLayout { public const int SetFontCollection = 30; public const int SetFontFamilyName = 31;
        public const int SetFontWeight = 32; public const int SetFontStyle = 33; public const int SetTypography = 40;
        public const int Draw = 58; public const int GetMetrics = 60; }
    public static class IModalWindow { public const int Show = 3; }
    public static class IFileDialog { public const int SetOptions = 9; public const int GetOptions = 10; public const int SetFolder = 12;
        public const int SetFileName = 15; public const int SetOkButtonLabel = 18; public const int GetResult = 20; }
    public static class IFileOpenDialog { public const int GetResults = 27; }
    public static class IShellItemArray { public const int GetCount = 7; public const int GetItemAt = 8; }
    public static class IShellItem { public const int BindToHandler = 3; public const int GetDisplayName = 5; }
    public static class IDropTarget { public const int DragEnter = 3; public const int DragOver = 4; public const int DragLeave = 5;
        public const int Drop = 6; }
    public static class IDropTargetHelper { public const int DragEnter = 3; public const int DragLeave = 4; public const int DragOver = 5;
        public const int Drop = 6; }
    public static class IDataObject { public const int GetData = 3; }
    public static class IDWriteTextLayout2 { public const int SetFontFallback = 78; }
    public static class IDWriteTypography { public const int AddFontFeature = 3; }
    public static class IDWriteFontFallbackBuilder { public const int AddMapping = 3; public const int AddMappings = 4;
        public const int CreateFontFallback = 5; }
    public static class IDWritePixelSnapping { public const int IsPixelSnappingDisabled = 3; public const int GetCurrentTransform = 4;
        public const int GetPixelsPerDip = 5; }
    public static class IDWriteTextRenderer { public const int DrawGlyphRun = 6; public const int DrawUnderline = 7;
        public const int DrawStrikethrough = 8; public const int DrawInlineObject = 9; }
    public static class IDWriteGlyphRunAnalysis { public const int GetAlphaTextureBounds = 3; public const int CreateAlphaTexture = 4; }
    public static class IDWriteColorGlyphRunEnumerator { public const int MoveNext = 3; public const int GetCurrentRun = 4; }
}
