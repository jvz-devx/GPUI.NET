# Gpx.DevTools

Development-only tools for Gpx apps: element inspector and input record/replay. Reference it for Debug builds only so it can never reach a shipped binary:

```xml
<ItemGroup Condition="'$(Configuration)' == 'Debug'">
  <PackageReference Include="Gpx.DevTools" Version="..." />
</ItemGroup>
<PropertyGroup Condition="'$(Configuration)' == 'Debug'">
  <DefineConstants>$(DefineConstants);GPX_DEVTOOLS</DefineConstants>
</PropertyGroup>
```

**Status:** local prerelease (`-local` version) built from the GPUI.NET source tree. It is not published and not a 1.0. No licence has been chosen for GPUI.NET yet, so this package carries no licence grant.

Target framework: `net11.0`. Trimming and Native AOT compatible. Full package matrix and per-RID claims: `docs/PACKAGING.md` in the source tree.
