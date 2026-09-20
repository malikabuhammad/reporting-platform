# ADR-005: Web and Desktop use the same report schema

## Status

Accepted — 2026-09-19

## Context

The product will offer a web designer/viewer and a desktop designer/viewer. Products that grew a
desktop tool first and a web tool later often ended up with two formats, import/export converters,
and features that exist on only one side. Users then discover that a report edited on the desktop
"mostly" opens on the web.

## Decision

1. There is exactly **one** report format: the versioned JSON Report Definition of ADR-001. There
   is no "desktop format" and no "web format", and no platform-specific sections inside the format.
2. The long-term plan is **one designer codebase** (Angular) running in the browser and inside a
   desktop shell. The choice of shell (e.g. Tauri) is deliberately not made now.
3. Anything platform-specific (file dialogs, local fonts, printing) belongs to the host shell, never
   to the definition.
4. Rendering results are identical across platforms because every platform uses the same engine and
   the same RenderedDocument (ADR-003), and because fonts are explicit inputs rather than "whatever
   is installed" (ADR-007/008).

## Consequences

- A report authored anywhere opens everywhere, with no converters to build or test.
- Feature parity between web and desktop is the default rather than a project.
- The schema must avoid concepts that only make sense on one platform (absolute file paths to
  images or fonts, OS font names as the sole font identity, printer names).
- A desktop designer needs access to the engine for preview (local engine process or a server).
  How is decided when the desktop shell is evaluated; nothing in the engine assumes either.
- No desktop technology (Electron, Tauri, MAUI, WPF) is introduced until its epic starts.
