using System.Runtime.InteropServices;
using System.Text;

namespace Gpx.Platform.Linux.Input.Ime;

// XIM needs only a handful of legacy encodings. Registering CodePagesEncodingProvider globally changes
// the host application's Encoding.GetEncoding and links the entire code-page database into every AOT app.
// Keep one glibc converter for the current run. All the source encodings here are stateless.
internal sealed partial class CompoundTextDecoder : IDisposable
{
    int _page;
    nint _handle = -1;

    public void Dispose()
    {
        if (_handle != -1) iconv_close(_handle);
        _handle = -1;
    }

    static string Name(int page) => page switch
    {
        936 => "GBK", 950 => "BIG5", 54936 => "GB18030",
        51932 => "EUC-JP", 51949 => "EUC-KR", 874 => "CP874",
        20866 => "KOI8-R", 21866 => "KOI8-U",
        _ => $"ISO-8859-{page - 28590}",
    };

    public unsafe void Append(StringBuilder text, int page, ReadOnlySpan<byte> bytes)
    {
        // The protocol tests also run on hosts without glibc. A Linux AOT publish drops this branch.
        if (!OperatingSystem.IsLinux())
        {
            var provider = CodePagesEncodingProvider.Instance;
            var encoding = provider.GetEncoding(page) ?? (page switch
            {
                51932 => provider.GetEncoding(20932), 51949 => provider.GetEncoding(949), _ => null,
            });
            text.Append(encoding is null ? "\uFFFD" : encoding.GetString(bytes));
            return;
        }

        if (_page != page)
        {
            Dispose();
            _handle = iconv_open("UTF-16LE", Name(page));
            _page = page;
        }
        if (_handle == -1) { text.Append('\uFFFD'); return; }

        char* buffer = stackalloc char[128];
        fixed (byte* start = bytes)
        {
            byte* input = start;
            nuint left = (nuint)bytes.Length;
            while (left > 0)
            {
                char* output = buffer;
                nuint available = 128 * sizeof(char);
                nuint result = iconv(_handle, &input, &left, &output, &available);
                int error = Marshal.GetLastPInvokeError();
                text.Append(buffer, (int)(output - buffer));
                if (result != nuint.MaxValue || left == 0) break;
                if (error == 7) continue; // E2BIG: flush the output and resume on the same input.
                // Invalid or truncated sequence. Keep any valid suffix.
                text.Append('\uFFFD');
                input++;
                left--;
            }
        }
    }

    [LibraryImport("libc.so.6", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint iconv_open(string to, string from);
    [LibraryImport("libc.so.6", SetLastError = true)]
    private static unsafe partial nuint iconv(nint converter, byte** input, nuint* left, char** output, nuint* available);
    [LibraryImport("libc.so.6")]
    private static partial int iconv_close(nint converter);
}
