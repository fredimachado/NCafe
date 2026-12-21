# Notes for agents working on NCafe

The documentation site in `docs/` is the guide to this repository: how to run NCafe, how each service works, and how to
change it. Start with `docs/contributing/` before changing code, tests, contracts or docs.

## Documentation and the PDF books

The site and the PDF books are made from the same Markdown pages, in English (`docs/`) and Brazilian Portuguese
(`docs/pt-BR/`). A change to a page changes both, so:

- Change every language. `npm run build` in `docs/` fails when a translation is missing a page or a section.
- After changing pages, the book's layout or its text, build the books and look at the pages you changed:
  `npm run book` in `docs/` (once per machine: `npx playwright install chromium`). Treat every warning it prints as
  something to fix. `npm run book -- --sample` is a quick build for layout work.
- The PDFs go to `docs/book/dist/`, which git ignores. Never commit them.

### Releasing a new version of the book

The book is versioned on its own, separately from the code. Its version and publication date are in
`docs/book/edition.json`. The title page shows the version. The copyright page shows both.

1. Pick the version: raise the last number for corrections, the middle one when pages or sections are added or
   rewritten, the first one when the book's structure changes (parts or the order of chapters). Decide from what
   changed in `docs/` since the last `book-v*` tag: `git diff --stat book-v<last>..HEAD -- docs/`. Check a version
   you were given the same way. If the rules give another one, tell the owner which one and why, and wait for their
   answer before you change anything.
2. Change `version` and `date` in `docs/book/edition.json`.
3. Add a `## <version>` section at the top of `docs/book/CHANGELOG.md` saying what changed. Its text becomes the
   release notes, so the heading must match the version exactly.
4. Merge the change to `main`.
5. Tag that commit `book-v<version>`, for example `book-v1.1.0`, and push the tag.

The Book workflow (`.github/workflows/book.yml`) then builds both books, fails if the tag doesn't match
`edition.json` or the changelog has no section for the version, and publishes the PDFs as a GitHub release marked
as latest, with copies named without the version (`NCafe-en.pdf`, `NCafe-pt-BR.pdf`). The README and the site's home
page link to `releases/latest/download/<that name>`, so:

- Keep those file names. Renaming a book's `file` in `docs/book/locales/` breaks the links.
- Never mark another release in this repository as latest. The links would then point at a release with no books.

Pushing the tag publishes a release, so it needs the owner's go-ahead. Don't push a `book-v*` tag, or bump the
version, unless you were asked to release the book.

The full guide, including how the book is built, is in "Make the PDF books" on the "Edit this site" page
(`docs/contributing/docs.md`).
