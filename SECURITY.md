# Security policy

## Reporting a vulnerability

Report vulnerabilities privately through GitHub Security Advisories:
<https://github.com/jvz-devx/GPUI.NET/security/advisories/new>

Do not open a public issue, pull request or discussion for a suspected vulnerability. If the advisory form is unavailable to
you, open an issue that asks for a private contact and leave out every technical detail.

## Supported versions

| Version | Security fixes |
|---|---|
| `0.1.0-preview.*` | Yes, in the next preview. Older previews get no backports. |
| `1.x` (after the first stable release) | Planned for the latest `1.x` minor. The support window is announced with `1.0.0`. |
| `*-local` | No. These are local test builds and are never published. |
| Anything else | No. |

All `Gpx.*` packages are released together at one version. A fix ships as a new version of the whole set.

## What to include

- The package IDs and version, or the source commit.
- The target RID (`osx-arm64`, `win-x64`, `linux-x64`), OS version, JIT or Native AOT, and the renderer (`metal`, `wgpu`,
  `software`).
- The affected feature or API, and the impact you observed or expect.
- Steps or a minimal project that reproduce it.
- Whether the issue is already public, and any disclosure date you are working towards.

Leave out credentials, tokens and personal data that the report does not need.

## What happens next

The project has no published response deadline; see the [support policy](docs/PLATFORMS.md#support-policy). Reports are triaged in the private advisory. A confirmed issue is fixed in a new
release, and the advisory is then published with credit to the reporter unless they ask otherwise.

## Scope

In scope: the `Gpx.*` packages, the macOS native shim, the packaging and developer scripts in this repository and the
example apps. Vulnerabilities in third-party components (wgpu-native, the .NET runtime, OS libraries) belong with their
upstream projects. Report them here as well when the way GPUI.NET bundles or calls them makes the problem worse. See
[Third-party notices](THIRD_PARTY_NOTICES.md) and [Security and rights](docs/SECURITY-AND-RIGHTS.md).
