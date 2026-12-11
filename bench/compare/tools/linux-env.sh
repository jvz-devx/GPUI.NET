#!/usr/bin/env bash
# Prints `export` lines for running the comparison apps on this NixOS desktop session (source it: eval "$(tools/linux-env.sh x11)").
# Both apps load X11/Wayland/GL/Vulkan libraries with dlopen, so they get the same library path: the runtime libraries from
# nixpkgs plus the system's Mesa drivers (/run/opengl-driver/lib).
# usage: linux-env.sh <x11|wayland>
set -euo pipefail
mode=${1:?x11|wayland}
pkgs=(libglvnd vulkan-loader wayland libxkbcommon libx11 libxext libxrender libxrandr libxi libxcursor libice libsm libxcb
      fontconfig.lib freetype icu openssl zlib)
libs=""
for p in $(nix build --no-link --print-out-paths "${pkgs[@]/#/nixpkgs#}"); do
  [ -d "$p/lib" ] && libs="$libs:$p/lib"
done
uid=$(id -u)
echo "export LD_LIBRARY_PATH='/run/opengl-driver/lib$libs'"
echo "export XDG_RUNTIME_DIR=/run/user/$uid DBUS_SESSION_BUS_ADDRESS=unix:path=/run/user/$uid/bus"
case "$mode" in
  x11) echo "export DISPLAY=:0 XAUTHORITY='$(ls /run/user/"$uid"/.mutter-Xwaylandauth.* | head -1)' GPX_LINUX_BACKEND=x11"
       echo "unset WAYLAND_DISPLAY" ;;
  wayland) echo "export WAYLAND_DISPLAY=wayland-0 GPX_LINUX_BACKEND=wayland CMP_AVALONIA_WAYLAND=1"
       echo "unset DISPLAY XAUTHORITY" ;;
  *) echo "mode x11|wayland" >&2; exit 2 ;;
esac
