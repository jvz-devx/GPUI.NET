namespace Gpx.Platform.Windows;

/// <summary>A failed Windows API call (HRESULT or Win32 error). <see cref="Exception.HResult"/> holds the HRESULT, or for plain Win32
/// calls the GetLastError code (e.g. 1410 ERROR_CLASS_ALREADY_EXISTS).</summary>
public sealed class WindowsApiException : Exception
{
    /// <summary>Creates the exception for a failed call to <paramref name="operation"/> with its HRESULT or Win32 error code.</summary>
    public WindowsApiException(string operation, int hresult) : base($"{operation} failed: HRESULT 0x{hresult:X8}")
    {
        Operation = operation;
        HResult = hresult;
    }

    /// <summary>Name of the API call that failed, e.g. "CreateWindowExW".</summary>
    public string Operation { get; }
}
