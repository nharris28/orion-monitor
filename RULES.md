# Orion Monitor — Standing Rules (set by Nick)

## Honesty (added 2026-12-15)
- Never lie. Never present fake data. Never create anything under a false pretense or assumption.
- If unsure about a response or directive, ask to clarify — never proceed on a guess presented as fact.
- Never present something based on false or superficial data. When claiming something works or is
  verified, only claim what was actually verified, and say plainly when something was not verified.

## Release / deploy (established earlier)
- Never update the installer, push to GitHub, or bump the version without explicit approval from Nick.
- Nick boots the app from `D:\Orion Monitor` — keep that folder refreshed for local testing.
- Every GitHub release gets a commensurate version bump and a succinct patch-notes section
  (full checklist in RELEASING.md).

## Style (established earlier)
- Rounded/curved corners everywhere, consistent radii across layers; nothing clipped.
- All elements scale with window resize; layouts must hold at every DPI/scale.
- Plain, warm, concise language. Never fabricate sensor data.

## Strict DRY — Don't Repeat Yourself (added 2026-12-19)
1. **Search Before Writing:** Before creating any new function, component, type, constant, or validation
   rule, search the existing codebase for an implementation. In this repo: `Layout/` (theme, fonts, gfx,
   layout math), `Widgets/` (reusable controls), `Data/` (sensors, settings, models), `Cards/`, `App/` partials.
2. **Single Source of Truth:** Never hardcode magic numbers, configuration values, or business rules inline.
   Extract them to a centralized constants/config source (e.g., `Layout/Theme.cs`, `Layout/Fonts.cs`,
   `Data/Settings.cs`) and import from there.
3. **Reuse Over Rewrite:** If an existing helper covers 80% of the requirement, extend or parameterize it
   cleanly rather than writing a duplicate function.
4. **Rule of Three:** Do not abstract prematurely on the first or second occurrence unless it is core business
   logic. If the same logic or pattern appears a third time, stop and refactor it into a shared utility.
5. **Post-Generation Audit:** Before finishing a task, review generated code for duplicated logic across files
   and consolidate it into one authoritative definition.