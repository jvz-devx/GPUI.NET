#!/usr/bin/env bash
# Exercise the packaged skill, including dotnet new substitutions and hidden files.
set -euo pipefail
cd "$(dirname "$0")/../.."
dotnet=${DOTNET:-dotnet}
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
"$dotnet" pack src/Gpx.Templates -o "$work/feed"
export DOTNET_CLI_HOME="$work/home" DOTNET_GENERATE_ASPNET_CERTIFICATE=false DOTNET_NOLOGO=1
"$dotnet" new install "$work"/feed/Gpx.Templates.*.nupkg
"$dotnet" new gpx-app -n SkillSample -o "$work/app"
skill="$work/app/.agents/skills/gpx-app"
test -f "$work/app/CLAUDE.md"
test -f "$skill/SKILL.md"

# One source file per fence, compiled together against this checkout. Report errors at the Markdown line.
mkdir "$work/src"
awk -v out="$work/src" '
  /^```(csharp|cs|c#)\r?$/ {
    file = out "/" ++n ".cs"
    print "#line " FNR + 1 " \"" FILENAME "\"" > file
    next
  }
  file && /^```\r?$/ { close(file); file = ""; next }
  file { print > file }
  END { if (!n || file) exit 1; print "Compiling " n " Gpx app skill snippets" }
' "$skill"/SKILL.md "$skill"/references/*.md
cat > "$work/Check.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="src/*.cs" />
    <ProjectReference Include="$PWD/src/Gpx.Kit/Gpx.Kit.csproj" />
    <ProjectReference Include="$PWD/src/Gpx.Testing/Gpx.Testing.csproj" />
    <ProjectReference Include="$PWD/src/Gpx.Analyzers/Gpx.Analyzers.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
  </ItemGroup>
</Project>
EOF
"$dotnet" run --project "$work/Check.csproj"
