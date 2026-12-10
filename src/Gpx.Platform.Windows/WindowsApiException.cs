namespace Gpx.Platform.Windows;

/// <summary>A failed Windows API call. <see cref="Exception.HResult"/> holds the HRESULT, or GetLastError for plain Win32 calls.</summary>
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
