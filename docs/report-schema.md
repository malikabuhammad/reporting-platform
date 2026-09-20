# Report Schema

The **Report Definition** is the versioned JSON document that describes a report template. It is the
single source of truth shared by the web designer, the desktop designer, the server, the SDKs, the
CLI and the engine. The C# model lives in `src/Reporting.Schema`; the only supported way to read or
write the JSON is `ReportSerializer`.

Current schema version: **1.0**

## 1. What the definition is — and is not

It **is** a declarative description: pages, components, their geometry, their style and their text.
(Expressions will be added by EPIC 3; version 1.0 has none.)

It must **never** contain:

| Never in the definition | Why |
|---|---|
| Runtime data (rows, values) | A template is reused with different data. Data arrives at render time. |
| Layout results (measured heights, page breaks, page count) | They are *outputs* of the engine and depend on data and fonts. |
| Designer state (selection, zoom, undo stack, grid settings) | The file must not change because someone looked at it; diffs must reflect real changes. |
| Code, scripts, event handlers | See ADR-004. A definition must be safe to render when it comes from an untrusted tenant. |
| Exporter-specific settings baked into components (PDF objects etc.) | See ADR-003 / ADR-008. |
| Connection strings, credentials | Secrets do not belong in a template that gets e-mailed and committed to git. |

## 2. Example

[`samples/hello-report.json`](../samples/hello-report.json):

```json
{
  "schemaVersion": "1.0",
  "name": "HelloReport",
  "pages": [
    {
      "size": { "width": 210, "height": 297 },
      "components": [
        {
          "type": "text",
          "name": "Greeting",
          "position": { "x": 20, "y": 20 },
          "size": { "width": 170, "height": 12 },
          "text": "Hello, World! مرحبا بالعالم",
          "style": {
            "fontFamily": "Noto Naskh Arabic",
            "fontSize": 18,
            "bold": true,
            "italic": false,
            "color": "#1F2937",
            "horizontalAlignment": "center",
            "direction": "rtl"
          }
        }
      ]
    }
  ]
}
```

## 3. Reference (version 1.0)

Property names are camelCase. Enum values are camelCase strings, never numbers. **R** = required.

### Report (root)

| Property | Type | | Notes |
|---|---|---|---|
| `schemaVersion` | string `"major.minor"` | R | See §5. Always written first. |
| `name` | string | R | Identifies the report for humans and, later, the server. |
| `pages` | Page[] | R | Page *templates*. One template may produce many physical pages once pagination exists. |

### Page

| Property | Type | | Notes |
|---|---|---|---|
| `size` | Size | R | Physical page size in mm. |
| `components` | Component[] | | Default `[]`. Positioned relative to the page's top-left corner. |

There is no `"A4"` and no `orientation`. A page stores explicit dimensions; landscape is simply
`width > height`. Reason: a name *plus* dimensions *plus* an orientation can contradict each other
(`"A4"`, `landscape`, 210×297?), and every consumer would need a rule for which one wins. With one
representation there is nothing to get wrong. Designers show "A4 / Landscape" by recognising the
dimensions; code uses `PaperSizes.A4Portrait`.

### Component (common to all component types)

| Property | Type | | Notes |
|---|---|---|---|
| `type` | string | R | Discriminator. Known values: `"text"`. May appear anywhere in the object. |
| `name` | string | R | Shown in the designer's report tree; used in validation messages and later in expressions. |
| `position` | Position | R | Top-left corner, mm, relative to the container. |
| `size` | Size | R | mm. |

### Text component (`"type": "text"`)

| Property | Type | | Notes |
|---|---|---|---|
| `text` | string | R | **Plain text**, shown exactly as written. See §4. |
| `style` | TextStyle | R | |

### TextStyle

| Property | Type | | Default | Notes |
|---|---|---|---|---|
| `fontFamily` | string | R | | No default on purpose: a hidden default font makes output depend on the rendering machine. |
| `fontSize` | number | R | | In **points**. |
| `bold` | boolean | | `false` | |
| `italic` | boolean | | `false` | |
| `color` | Color | | `"#000000"` | |
| `horizontalAlignment` | `start` \| `center` \| `end` | | `start` | **Logical**: `start` is left for LTR text, right for RTL text. |
| `direction` | `ltr` \| `rtl` | | `ltr` | The base paragraph direction for the Unicode BiDi algorithm. |

### Value types

| Type | JSON | Notes |
|---|---|---|
| Position | `{ "x": number, "y": number }` | mm. Both required. |
| Size | `{ "width": number, "height": number }` | mm. Both required. |
| Color | `"#RRGGBB"` or `"#RRGGBBAA"` | sRGB, CSS channel order. Opaque colours are written in the short form. |

## 4. Design decisions

**Millimetres for geometry, points for fonts.** See [ADR-009](adr/ADR-009-geometry-in-millimetres.md).

**Coordinates are physical, alignment is logical.** `x` always grows to the right and `y` downwards,
also in an Arabic report. Mirroring a coordinate system based on direction makes every geometric
operation in the designer (snap, align, resize) direction-dependent, for no benefit. What *does*
depend on direction is text, so direction lives on the text style and alignment is expressed as
`start`/`end`. `direction` does not reverse anything; it is the input to the BiDi algorithm, which the
layout engine runs with a real shaping engine (ADR-007).

**`text` is plain text.** No character is reserved and nothing is interpreted: `Hello {world}` is
shown as `Hello {world}`. Expressions will later be embedded with an explicit delimiter such as
`{{ Invoice.Customer.Name }}`; the exact syntax and its escaping rules are defined by the
expression-language ticket (EPIC 3), not before. Because that changes how some existing strings
would be read, it will be introduced through the versioning rules of §5 — it is not pre-empted here
by reserving characters that users legitimately type.

**Polymorphism by a `type` discriminator.** Adding a component type is one record and one
`[JsonDerivedType]` line. Unknown `type` values are an error (see next point).

**Reading is strict.** Unknown properties, missing required properties, `null` for non-nullable
values, numeric enum values and unknown component types are all errors
(`ReportSchemaException`). Rationale: this format is written by humans and by multiple tools. A
lenient reader turns the typo `"fontsize"` into a report that silently renders with the wrong size,
and a load-then-save cycle silently deletes what it did not understand. For a product whose output
is invoices, a loud failure is the better failure. If designers later need to persist private
metadata, an explicit, namespaced extension property will be added rather than relaxing strictness.

**Writing is canonical.** Indented, all properties written including defaults, non-ASCII text kept
readable (Arabic is not turned into `\uXXXX`). Report files are meant to live in git and be diffed.

**Immutable records in C#.** The model is a value description. Immutability makes it safe to cache
and share a loaded definition between concurrent renders on a server. Note that record equality
compares list members by reference; compare serialized JSON to compare definitions.

## 5. Versioning

`schemaVersion` is `"major.minor"`.

- **Minor** — additive change (new optional property, new component type, new enum value). Older
  documents load unchanged.
- **Major** — breaking change. Older documents need a migration step while loading.

Reader rules, implemented in `ReportSerializer.Deserialize`:

| Document version | Behaviour | Why |
|---|---|---|
| missing / malformed | error | A file without a version cannot be migrated safely later. |
| = current | load | |
| older, migration exists | migrate, then load | *(no migrations exist yet)* |
| older, no migration | error | |
| **newer (minor or major)** | **error: "upgrade the engine"** | A newer document may use features this build does not know. Rendering would silently omit them; saving would silently delete them. |

The writer always writes the current version. The in-memory model therefore exists in exactly one
shape — the latest — and engine code never branches on version. Migrations will operate on the JSON
tree (`JsonNode`) *before* binding to the C# model; the hook point is marked in
`ReportSerializer.Deserialize`. No migration framework is built until the first migration exists.

Until the first public release, 1.0 is allowed to change without a version bump; after that, every
change follows the rules above. (This must be revisited at release time — tracked in the backlog.)

## 6. What is deliberately missing

Not forgotten — postponed until a renderer needs it (see [backlog.md](backlog.md)): page margins,
bands, tables, images, lines/shapes, borders, backgrounds, padding, vertical alignment, word-wrap and
`canGrow` flags, named/shared styles, data source declarations, parameters, semantic validation
(unique names, positive sizes), and a published JSON Schema file for editor/designer tooling.

## 7. Planned growth without breaking 1.0 documents

- **Margins**: added as an optional page property defaulting to zero; component positions become
  relative to the content area, which at zero margins *is* the page — existing documents keep their meaning.
- **Bands**: introduced as *container components* (`"type": "dataBand"` etc. with their own
  `components`), the same way Stimulsoft models them. A page that places components directly, as
  1.0 does, stays valid: it is static content.
- **New component types / style properties**: additive, minor version.
