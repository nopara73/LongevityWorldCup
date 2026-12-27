# LongevityWorldCup

- Use [DESIGN.md](DESIGN.md) for UI and [the glossary](UBIQUITOUS_LANGUAGE.md) for terms. Keep implementation details in source and tests. Edit these guides or agent instructions only on explicit request.
- Preserve the product's humor, names and approved wording. Leave surrounding copy alone. Keep "Questions, concerns, or signs of aging? Reply to this email." and "Update profile request..." exactly unless asked to change them.
- Fix the root cause and verify affected paths, including desktop and mobile in a browser for UI changes.
- This is a mature codebase. Prefer existing tests and add new ones only when necessary to cover important behavior they miss.
- For small copy or styling edits, use focused checks and promptly report the verified push and current deployment status.
- Edit scripts in `LongevityWorldCup.Website/Frontend`. Never commit generated `wwwroot/js`. See [Frontend/README.md](LongevityWorldCup.Website/Frontend/README.md) for loading and publishing. Keep temporary files and screenshots in `.artifacts/`.

## Publication

- Unless instructed otherwise, commit verified changes and push directly to `master` without a PR. In a user-selected separate checkout or worktree, push a task branch and open a PR targeting `master` or the requested base. Leave it unmerged. Verify the remote commit and any PR.
- Coordinate pushes. Never stage unrelated edits, reset or stash others' work, switch a shared checkout or force-push. Reconcile concurrent `master` updates in an isolated checkout.
- Before production SSH changes, read [ServerDeployment.md](LongevityWorldCup.Documentation/ServerDeployment.md) and use `ssh lwc-server`. Verify the deployed commit, `/health` and affected behavior before calling a change live.
