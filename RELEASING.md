# Releasing Orion Monitor — the rules

**Every GitHub release gets a commensurate version bump. No exceptions.**
A release is never pushed to GitHub without the version being raised first.

**Every version update pushed to GitHub gets a succinct patch-notes section.**
Written for a non-technical reader: 3–8 short bullets, plain language, no jargon,
covering what changed (features, fixes, visuals). It lives in two places, kept
identical: the GitHub Release body, and the repo-root `CHANGELOG.md` (newest
version first — it is the single source of truth; the in-app "Check for updates"
prompt displays the GitHub release body, so this file drives what updaters see).
Draft it as part of the release checklist — never an afterthought.

## Version bump checklist (do all of these together, in one pass)

1. **Decide the new version** `X.Y.Z` (semantic: major = breaking/structural, minor = new features, patch = fixes/tweaks).
2. **Bump `HwMonitor.csproj`** → `<Version>X.Y.Z</Version>` — the app's single source of truth; the in-app "Check for updates" feature compares against this.
3. **Bump `OrionMonitor.iss`** → `MyAppVersion` define (installer version + output filename).
4. **Clean publish (mandatory, non-negotiable):** wipe a fresh empty directory, then
   `dotnet publish -c Release -r win-x64 --self-contained true -o <empty dir>`. Self-contained is what
   ships (the README promises "nothing else to install"), and the RID flag is what
   selects the WORKING build of `System.Threading.AccessControl` (see RULES.md rule 12 — the generic
   variant silently kills all sensor reading). Never package from an incrementally updated folder.
   **Gate:** run `<empty dir>\OrionMonitor.exe --dump` — must print real sensor lines (~200, 0 exceptions).
   Verify `System.Threading.AccessControl.dll` in the publish output is the win variant (MD5 `0fa42eca…`).
5. **Build the installer** with Inno Setup from that clean publish dir (`/DMyAppSource=<dir>`)
   → `OrionMonitorSetup-X.Y.Z.exe` / `.zip` (asset name must carry the version).
   Sanity-check the zip size against the previous release (see RULES.md rule 14).
   **SHA256 (mandatory since 1.7.9):** compute `Get-FileHash -Algorithm SHA256 <zip>` and upload the
   digest as a `<zipname>.sha256` asset next to the zip (content: the 64-hex digest, or a bare
   `hash  filename` line — the updater extracts the first 64-hex run). The in-app updater verifies
   the download against it when present; a release shipped WITHOUT this asset still installs (the
   gate only arms when the asset exists), but every release must publish one.
6. **Tag the commit**: `git tag vX.Y.Z` on the release commit; push the tag.
7. **Publish the GitHub release** `vX.Y.Z` with the installer zip as the asset.
8. **Delete the previous release** from GitHub (keep only the latest online).
9. Write the **succinct patch-notes section** (see rule above): 3–8 plain-language bullets for this version.
10. Update the root `CHANGELOG.md` — prepend the new version's section (newest first); the same text becomes the GitHub Release body (and what the in-app update prompt shows).
11. **Verify the shipped artifact** (RULES.md rule 15): confirm the GitHub release asset exists with the
    expected name and size — the v1.7.4 incident proved local success ≠ published correctness.

## PawnIO sensor driver (bundled since the 1.4.x line)

The installer checks for the PawnIO kernel driver (registry key
`HKLM\SYSTEM\CurrentControlSet\Services\PawnIO`, fallback `{sys}\PawnIOLib.dll`).
If missing, it offers to run the bundled official installer
(`vendor/PawnIO_setup-2.2.0.exe`, from github.com/namazso/PawnIO.Setup).
Without PawnIO, CPU and RAM temperature sensors read as "n/a" (GPU temp, SSD temp,
and CPU load still work — they don't need the driver). If a newer PawnIO release
comes out, refresh the bundled copy and rename the `#define`/`ExtractTemporaryFile`
references in `OrionMonitor.iss`.

## Notes

- The user has asked that installers only be updated on explicit approval — never push a release without being told to.
- The update checker ("Options → Updates → Check for Updates") requires the repo to be **public**; the GitHub API returns 404 for private repos when called without a token, and the app deliberately ships no token.
- Unauthenticated GitHub API rate limit is 60 requests/hour per IP — plenty for manual update checks.