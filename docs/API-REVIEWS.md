# Public API review records

Each entry identifies the Git tree of the complete `api/` directory, the reviewer and the consumer impact.
The initial entry pins the existing contracts. It does not declare 1.0 readiness.

- 033c9cbf88dd1715de1b0700972286a554d69af1 initial : Existing API at 4d8a7a8a, unchanged when architecture checks were introduced.
- c9352fd11d31498d5c7e0790270c167ba938b25c R15-NOTES : Additive. Gpx.Kit TextField.AriaLabel(string) names a text field that has no visible label (a search box); it overrides Label as the accessible name. No migration.
