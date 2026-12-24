# BusOwl repository instructions

- Target .NET 11 and `net11.0` only.
- BusOwl is a browser-hosted Blazor WebAssembly PWA, not MAUI or a native Android application.
- Never place BODS, TfL, Google or other provider secrets in client code, static assets, tests, logs or committed configuration.
- Keep live vehicle position provenance separate from TfL arrival-prediction provenance.
- Treat BODS numeric direction references as provider data, not an automatic inbound/outbound mapping.
- Prefer same-origin HTTPS API calls in production and secure HttpOnly cookies for authenticated browser sessions.
- Use deterministic sanitised fixtures for tests; never call live transport APIs from automated tests.
- Preserve nullable reference types, cancellation-token flow and explicit error handling.
- Update `doc\progress.md` with stage evidence and mark unverified browser/device checks explicitly.

## Repository skills

Read and follow the relevant skill before working in its area. These files contain project-specific patterns and test guidance; treat current source and tests as authoritative if guidance becomes stale.

- [Blazor component testing](./skills/blazor-component-testing/SKILL.md) - UI component test approach; bUnit is not currently configured.
- [Dependency-injection registration](./skills/di-registration/SKILL.md) - service lifetimes, hosted services, and typed HTTP clients.
- [HTTP service testing](./skills/http-service-testing/SKILL.md) - deterministic tests for outbound HTTP integrations.

## General change guidance

- Prefer the smallest change that follows the existing design. Keep production behavior and tests aligned; add or update focused tests for behavior changes.
- For authorization changes, use the existing access/session abstractions and verify both allowed and denied cases. Do not rely on UI visibility as the only access check.
- Keep documentation and examples synchronized with the implementation. Do not copy illustrative snippets blindly; verify APIs, settings, and constants against current source.
