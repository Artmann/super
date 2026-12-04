export const github = "https://github.com/Artmann/super";
export const nuget = "https://www.nuget.org/packages/Super";

// Where the browser builds of the examples are served from. `dotnet run -c Release --project tools/Super.WebExamples`
// writes them to publish/examples/<Name>/, and copying that folder here (or pointing this at
// another host) makes the Play buttons start the real game.
export const gamesUrl = process.env.NEXT_PUBLIC_GAMES_URL ?? "/games";

export function sourceUrl(path: string): string {
  return `${github}/tree/main/${path}`;
}
