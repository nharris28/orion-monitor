# Releasing Orion Monitor — the rule

**Every GitHub release gets a commensurate version bump. No exceptions.**
A release is never pushed to GitHub without the version being raised first.

## Version bump checklist (do all of these together, in one pass)

1. **Decide the new version** `X.Y.Z` (semantic: major = breaking/structural, minor = new features, patch = fixes/tweaks).
2. **Bump `HwMonitor.csproj`** → `<Version>X.Y.Z</Version>` — the app's single source of truth; the in-app "Check for updates" feature compares against this.
3. **Bump `OrionMonitor.iss`** → `MyAppVersion` define (installer version + output filename).
4. **Build the installer** with Inno Setup → `OrionMonitorSetup-X.Y.Z.exe` / `.zip` (asset name must carry the version).
5. **Tag the commit**: `git tag vX.Y.Z` on the release commit; push the tag.
6. **Publish the GitHub release** `vX.Y.Z` with the installer zip as the asset.
7. **Delete the previous release** from GitHub (keep only the latest online).
8. Update `installer/release-notes.md` with the new version's changes.

## Notes

- The user has asked that installers only be updated on explicit approval — never push a release without being told to.
- The update checker ("Options → Updates → Check for Updates") requires the repo to be **public**; the GitHub API returns 404 for private repos when called without a token, and the app deliberately ships no token.
- Unauthenticated GitHub API rate limit is 60 requests/hour per IP — plenty for manual update checks.