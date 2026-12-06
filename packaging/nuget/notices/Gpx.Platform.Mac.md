# Third-party notices: Gpx.Platform.Mac

The native shim in this package (`libgpx_native.dylib`, `libgpx_native.a`, including the embedded compiled Metal shader library) is
written for GPUI.NET. It links only Apple system frameworks and contains no third-party source code.

- **Oklab**: the gradient interpolation in the Metal shader uses the published Oklab conversion matrices by Björn Ottosson
  (https://bottosson.github.io/posts/oklab/). Only the numeric constants of the colour space are used.
- **GPUI** (https://github.com/zed-industries/zed) was read as a reference for API shape and behaviour only; no GPUI source, shaders,
  comments, tests or assets are included.
- A Native AOT executable also links the .NET runtime (MIT, Copyright (c) .NET Foundation and Contributors). If you distribute one,
  include the .NET runtime notices: https://github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT
