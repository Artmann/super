# Super website

The site for Super: the home page, the docs, the examples and a page that plays each one.
It's a Next.js app that exports to plain static files, so any file host can serve it.

## Running it

```
npm install
npm run dev
```

Open http://localhost:3000.
`npm run dev` and `npm run build` first run `scripts/copy-docs.mjs`, which copies `../docs/media` to `public/doc-media` and the Markdown pages to `public/md`.
Git ignores both folders.

## Building it

```
npm run build
npm run lint
```

The build writes the whole site to `out/`.
Every page is rendered at build time, with code highlighted by Shiki.
`npm start` serves `out/` on http://localhost:3000, so you can check the build as it ships.
`next start` doesn't work with a static export.

## Testing it

```
npm test
```

The tests use Vitest and React Testing Library, and live in `tests/`.
They render every page, including each doc and each example's play page, and check that no link in the docs still points at a Markdown file.
They read `../docs` as the build does, so a broken doc fails them too.
The Website check on GitHub runs lint, the tests and the build for every pull request that changes `website/` or `docs/`.

## The docs

The pages come straight from `../docs`, so editing a doc there changes the site on the next build.
The sidebar follows the tables in `docs/README.md` and `docs/guides/README.md`, and only the pages those tables list are built.
Links to any other doc, such as the ones in `docs/design`, go to GitHub.
Search reads `search.json`, which the build writes from every page's title and headings.

## The examples

Each example's page plays its browser build in a frame.
It loads `<Name>/index.html` from `NEXT_PUBLIC_GAMES_URL`, which is `/games` unless you set it.
To play them locally, publish them and copy them in:

```
dotnet run -c Release --project ../tools/Super.WebExamples -- --no-serve
cp -r ../publish/examples public/games
```

Git ignores `public/games`.
When a build isn't there, the page says so instead of showing a broken frame.
The list of examples, their pictures and controls is in `lib/examples.ts`.

## Deploying it

The site deploys on Vercel with the settings in `vercel.json`.
In the Vercel project, set the Root Directory to `website` and leave "Include files outside the root directory" on, because the build reads `../docs`.
Vercel skips a build when a commit changes nothing in `website/` or `docs/`.
Set `NEXT_PUBLIC_GAMES_URL` in the project's environment variables once the games are hosted.

`out/` also works on any other static host.
The games are large, so you can host them somewhere else, such as a bucket behind a CDN, and build with `NEXT_PUBLIC_GAMES_URL` set to that address.
