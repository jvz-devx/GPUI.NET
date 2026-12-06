# Source me: sets up the project-local .NET 11 SDK and caches. Nothing global is changed.
# shellcheck shell=bash
GPX_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]:-$0}")/.." && pwd)"
export GPX_ROOT
unset SDKROOT CC CXX LD LDFLAGS CFLAGS CPPFLAGS NIX_CFLAGS_COMPILE NIX_LDFLAGS NIX_CC NIX_BINTOOLS DOTNET_ROOT_ARM64 MSBuildSDKsPath MSBuildExtensionsPath || true
export DOTNET_ROOT="$GPX_ROOT/.tools/dotnet-sdk-11.0.100"
export PATH="$DOTNET_ROOT:/usr/bin:/bin:/usr/sbin:/sbin:/opt/homebrew/bin"
export DOTNET_CLI_HOME="$GPX_ROOT/.cache/dotnet-home"
export NUGET_PACKAGES="$GPX_ROOT/.cache/nuget"
export NUGET_HTTP_CACHE_PATH="$GPX_ROOT/.cache/nuget-http"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1 \
       DOTNET_MULTILEVEL_LOOKUP=0 DOTNET_GENERATE_ASPNET_CERTIFICATE=false \
       DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=1 DOTNET_CLI_UI_LANGUAGE=en
# No resident build servers: a documented command must not leave MSBuild (/nodemode:8) or VBCSCompiler processes behind
# (lane Q, coord/issues/Q-root-build-servers.md). Costs a few seconds per build; gx already passes -nodeReuse:false.
export DOTNET_CLI_USE_MSBUILD_SERVER=0 UseSharedCompilation=false
# Cap compute: the Mac is shared with other work.
export GPX_MAXCPU="${GPX_MAXCPU:-4}"
mkdir -p "$DOTNET_CLI_HOME" "$NUGET_PACKAGES" "$NUGET_HTTP_CACHE_PATH" "$GPX_ROOT/.locks"
