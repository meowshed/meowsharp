---
name: Bug
about: Verified defect in MeowSharp
labels: type:bug
assignees: retran
---

<!--
Title: a plain sentence stating what is broken, with no BUG/type/scope prefix.
Apply one label per axis (see WORKFLOW.md): type:bug | area:<part> | priority:<level>
-->

> **Dependencies:** (list blocking issues as `#N, #M`, or remove if none)  
> **Violates:** `REQ-NNNN` (when known)

---

## Reproduction

<!-- The script, the smallest project or solution it runs against, and the client (MCP or command line). -->

## What the system does

<!-- Exact output, error, or changed files. Review local paths before sharing. -->

## What it should do, and why

<!-- Expected behavior per `project/specs/`, `project/requirements/`, or Roslyn's documentation. -->

## Triage

<!-- Owning part, broken invariant, severity, and why the defect occurs. -->

## Plan

1. Add a failing regression test.
2. Fix the owning mechanism (not a call-site workaround).
3. Update `project/` and the skills if needed, and verify with `mise run verify`.
