{
  description = "GPUI.NET development shell for Linux x64";
  inputs.nixpkgs.url = "github:NixOS/nixpkgs/nixos-unstable";

  outputs = { nixpkgs, ... }:
    let
      pkgs = nixpkgs.legacyPackages.x86_64-linux;
      version = (builtins.fromJSON (builtins.readFile ./global.json)).sdk.version;
      sdk = pkgs.stdenvNoCC.mkDerivation {
        pname = "dotnet-sdk";
        inherit version;
        src = pkgs.fetchurl {
          url = "https://builds.dotnet.microsoft.com/dotnet/Sdk/${version}/dotnet-sdk-${version}-linux-x64.tar.gz";
          hash = "sha256-b9uIIvR8zboo9Qfc1dkuYy1bmc0nkI1oOPDMV1vjO68=";
        };
        sourceRoot = ".";
        nativeBuildInputs = [ pkgs.autoPatchelfHook ];
        buildInputs = [ pkgs.stdenv.cc.cc.lib pkgs.lttng-ust_2_12 ];
        dontStrip = true;
        installPhase = ''
          mkdir -p "$out/share/dotnet" "$out/bin"
          cp -a . "$out/share/dotnet/"
          ln -s "$out/share/dotnet/dotnet" "$out/bin/dotnet"
        '';
      };
      libs = with pkgs; [
        icu openssl zlib krb5 fontconfig freetype harfbuzz fribidi libxkbcommon
        libx11 libxi libxrandr libxcursor wayland vulkan-loader librsvg cairo libwebp
        stdenv.cc.cc.lib
      ];
      fontsConf = pkgs.makeFontsConf {
        fontDirectories = with pkgs; [
          dejavu_fonts
          noto-fonts-cjk-sans
          noto-fonts-cjk-serif
          noto-fonts-color-emoji
        ];
      };
    in {
      devShells.x86_64-linux.default = pkgs.mkShell {
        packages = [ sdk pkgs.clang pkgs.lld pkgs.dbus pkgs.python3 pkgs.dafny ];
        DOTNET_ROOT = "${sdk}/share/dotnet";
        FONTCONFIG_FILE = "${fontsConf}";
        shellHook = ''
          export LD_LIBRARY_PATH="${pkgs.lib.makeLibraryPath libs}''${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
        '';
      };
    };
}
