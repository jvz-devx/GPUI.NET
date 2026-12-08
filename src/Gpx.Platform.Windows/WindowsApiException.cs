namespace Gpx.Platform.Windows;

/// <summary>A failed Windows API call (HRESULT or Win32 error).</summary>
public sealed class WindowsApiException(string operation, int hresult)
    : Exception($"{operation} failed: HRESULT 0x{hresult:X8}")
{
    /// <summary>Name of the API call that failed, e.g. "CreateWindowExW".</summary>
    public string Operation { get; } = operation;
    /// <summary>The HRESULT, or for plain Win32 calls the GetLastError code (e.g. 1410 ERROR_CLASS_ALREADY_EXISTS).</summary>
    public int HResult32 { get; } = hresult;
}
