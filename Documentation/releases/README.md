# Release notes

One markdown file per release tag, named **exactly** after the tag - `v1.0.0.md`, `v1.0.0-beta.1.md`, and so on. When you publish, the CI `release:github` job reads the file matching the tag being released and uses it to create the GitHub release.

## How a release happens

**Everything in step 1 goes into a single commit _before_ you tag.** The tag only points CI at a commit; the build reads the version and notes from that commit's files, never from the tag name - so anything you forget here ships mislabelled.

1. Prepare the release commit (notes + version + changelog, committed together):
   - **Notes** - copy `TEMPLATE.md` to `<tag>.md` (for example `v1.0.0.md`) and fill it in.
   - **Version** - bump `<Version>` in `Directory.Build.props` to match the tag. Package filenames and the in-app About box read this, **not** the git tag, so a mismatch ships binaries labelled with the old version.
   - **Changelog** - in `CHANGELOG.md`, move the `[Unreleased]` items into a dated `[<version>] - YYYY-MM-DD` section and refresh the compare links at the bottom.
   - Commit all of the above together.
2. Tag that commit and push: `git tag v1.0.0 && git push origin v1.0.0`. All platforms build automatically (tag pushes only).
3. Press play on the **`release:github`** job to publish. It mirrors the source and tag to GitHub and uploads every built package to the release.

## File format

YAML frontmatter carries the release metadata; everything after the closing `---` is the release body (plain markdown):

    ---
    title: Converge 1.0.0
    prerelease: false
    ---

    ## Highlights
    - ...

- **title** - the GitHub release title. Defaults to the tag if omitted.
- **prerelease** - `true` publishes it as a GitHub **Pre-release** (use for `-beta` / `-rc` tags). `false` (or omitted) = a full release.

A tag with no notes file builds but cannot publish - that is how interim tags stay private. A beta you want public is just a notes file with `prerelease: true`.

## Notes

- GitHub hosts the uploaded files directly (public, durable). GitLab CI artifacts (90-day, login-gated) cover internal testing - there is no GitLab release track.
- The job needs a GitHub PAT in the `GITHUB_PAT` CI variable (see the comment on `release:github` in `.gitlab-ci.yml`).
