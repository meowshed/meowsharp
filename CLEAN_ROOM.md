# Clean-room policy

MeowSharp is an independent project under Apache-2.0. This policy keeps
the provenance of every line clear. It applies to code, tests, skills,
documentation, and AI-assisted edits.

## Permitted sources

- **Public specifications and documentation:** the C# specification, the
  Model Context Protocol, and the public documentation of .NET, Roslyn,
  and MSBuild.
- **Open-source dependencies:** Roslyn, MSBuild, and other packages
  under a license compatible with Apache-2.0, used as packages. Reading
  their source to understand behavior is fine.
- **Adapted open-source code:** only from a compatible license, with the
  maintainer's approval, and with the upstream copyright notice and
  license kept.

## Prohibited sources

- **License-incompatible code:** do not copy, port, or translate code
  under the GPL, AGPL, or another incompatible license.
- **Proprietary tools:** do not decompile, inspect, or imitate the
  internals of proprietary or EULA-restricted IDEs, analyzers, or
  refactoring tools. Some components shipped with Visual Studio and its
  extensions are proprietary even where they build on Roslyn.
- **Confidential information:** do not use trade secrets, internal
  designs, or non-public code or tests obtained through current or
  former employment, contracting, or a non-disclosure agreement.

## Contributors with proprietary access

If you have or had access to the non-public source or design of a .NET
IDE, analyzer, or refactoring tool, confirm before contributing that
your work complies with your employment, IP-assignment, and
non-disclosure agreements. Base every contribution on permitted public
sources only. When in doubt, ask a maintainer first, without sharing
anything confidential.

## Tests and fixtures

Write fixture projects by hand and keep them minimal. Do not commit
third-party source as a test input.

## Certification and enforcement

By signing off a commit, the author certifies compliance with the
[Developer Certificate of Origin](https://developercertificate.org/) and
this policy. Maintainers may decline, revert, or remove a contribution
whose provenance is unclear. Report a concern privately through the
channel in [SECURITY.md](SECURITY.md).
