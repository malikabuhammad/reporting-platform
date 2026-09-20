# ADR-009: Report geometry is stored in millimetres, font sizes in points

## Status

Accepted — 2026-09-19

## Context

Every position and size in a report definition needs a unit. Once templates exist in customers'
hands, the unit is practically impossible to change. Options:

- **Points (1/72 in)** — native to PDF and fonts. But paper sizes become irrational numbers
  (A4 = 595.2756 × 841.8898 pt), which leads to accumulated rounding, "almost equal" comparisons
  and ugly diffs.
- **Pixels** — meaningless without a DPI; a classic source of bugs in older reporting tools.
- **A per-report unit setting** (cm / inch / hundredths of an inch, as some products offer) —
  every consumer of the format (C#, TypeScript, third parties) must implement conversion, and every
  value is ambiguous without reading another property. The flexibility is a *display* need, not a
  storage need.
- **Millimetres** — A-series paper, the target market and most print specifications are metric:
  A4 is exactly 210 × 297, margins are typically 10/15/20 mm. Values stay short and exact in JSON.

Font sizes are universally expressed in points, in every design tool and by every user.

## Decision

1. All geometry in the Report Definition (page size, positions, sizes, and later margins, border
   widths, paddings) is in **millimetres**, stored as JSON numbers (C# `double`).
2. **Font size** is in **points**. It is the only exception.
3. There is no unit property in the schema. Designers may *display* inches or centimetres; they
   always *store* millimetres.
4. The RenderedDocument chooses its own single unit independently (proposed: points, see
   rendering-pipeline.md §6); the layout engine converts (1 mm = 72/25.4 pt) in one place.

## Consequences

- Hand-written and machine-written templates have readable, exact numbers; A4 is `210 × 297`.
- No unit-conversion logic in any consumer of the schema.
- US Letter (215.9 × 279.4 mm) and inch-based designs are representable exactly enough in a
  `double`, though values look less tidy. Designers working in inches should snap in inches and
  store the converted millimetres.
- Values are `double`, so code must not rely on exact equality after arithmetic. The schema itself
  performs no arithmetic; the serializer round-trips doubles exactly (shortest round-trippable form).
- Exactly one conversion point (mm → pt) exists in the engine, which is easy to test.
