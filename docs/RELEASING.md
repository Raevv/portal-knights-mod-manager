# Releasing

1. The mods must have a public release first: the app contains a copy of it.
2. Change `<Version>` in `Directory.Build.props`, and add a section to `CHANGELOG.md`.
3. Commit everything.
4. Prepare the files:

   ```powershell
   .\scripts\release.ps1
   ```

   It downloads the latest public mods, runs the tests, builds the app, checks the repository, and writes `dist`:
   the exe, `app.json` (read by the app to find updates), `SHA256SUMS.txt`, `LICENSE.txt`, `THIRD_PARTY_NOTICES.md`
   and the release notes. It publishes nothing.
5. Try `dist\PortalKnightsModManager.exe`.
6. Push, then publish with the command shown by the script. Do not mark the release as a draft or a pre-release:
   `releases/latest` ignores those, and the app would not find the update.

Never replace a file of a published release. Publish a new version instead.
