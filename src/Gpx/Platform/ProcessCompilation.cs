using System.Runtime;

namespace Gpx;

/// <summary>JIT or Native AOT, for the environment facts the backends write into test evidence (Linux build_kind, Windows
/// execution_mode).</summary>
internal static class ProcessCompilation
{
    /// <summary>True in a Native AOT process, which has JIT-compiled no method. RuntimeFeature.IsDynamicCodeSupported cannot tell:
    /// PublishAot=true turns it off in the runtimeconfig of the JIT build too.</summary>
    internal static bool IsNativeAot => JitInfo.GetCompiledMethodCount() == 0;
}
