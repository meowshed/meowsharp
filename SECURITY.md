# Security policy

## Supported versions

Security fixes are made for the latest release, including pre-releases.

## Report a vulnerability

Do not open a public issue, pull request, or discussion for a suspected
vulnerability. Use GitHub private vulnerability reporting: [report a
vulnerability][report], or choose **Report a vulnerability** on the
repository's **Security** tab.

Include the affected version, the platform, the steps or files that
reproduce the problem, and what an attacker gains.

We aim to acknowledge a report within 7 calendar days and to give an
initial assessment within 14. Keep the details private until a fix is
released or we agree on a disclosure date with you.

## What MeowSharp trusts

MeowSharp runs C# scripts with the rights of the user who started the
daemon. It is not a sandbox. Loading a project also runs that project's
MSBuild code. Load only code you trust, and let your MCP client ask
before it runs a script.

In scope:

- **Daemon channel:** another user or a remote host connects to the
  daemon, or a web page reaches it through the browser.
- **Unrequested execution:** a script runs, or a project loads, without
  a request from a client of the same user.
- **Writes outside the request:** a preview changes files on disk.
- **Release artifacts:** a published package that is tampered with or
  doesn't match its source.

Out of scope: a script or the build of a loaded project doing what its
author wrote.

[report]: https://github.com/meowshed/meowsharp/security/advisories/new
