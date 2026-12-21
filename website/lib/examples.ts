export type Example = {
  slug: string;
  name: string;
  // The folder in examples/, which is also the folder its browser build is published to.
  folder: string;
  image: string;
  summary: string;
  about: string;
  tags: string[];
  shows: string;
  controls?: [string, string][];
  guide?: { title: string; href: string };
};

export const examples: Example[] = [
  {
    slug: "skylark",
    name: "Skylark",
    folder: "Skylark",
    image: "skylark-hero",
    summary: "A round yellow bird hops across islands in the sky to light the beacon.",
    about:
      "A small 3D platformer made only from Super's built-in shapes, drawn as a cartoon. Hop between islands, ride the lifts, push a crate to reach a high ledge, and find every gem to light the beacon.",
    tags: ["Game", "Toon"],
    shows: "Toon shading, a character controller, lifts, saved best times and a HUD.",
    controls: [
      ["Space", "Start and jump"],
      ["W A S D", "Walk"],
      ["Mouse", "Turn the camera"],
      ["R", "Start again"],
    ],
    guide: { title: "Build it with the platformer guide", href: "/docs/guides/platformer/" },
  },
  {
    slug: "outpost",
    name: "Outpost",
    folder: "Outpost",
    image: "outpost",
    summary: "Ten waves of walkers, runners and brutes, and the towers you build to stop them.",
    about:
      "A small tower defense made from built-in shapes. Ten waves follow a winding road to your base, and you spend gold on towers that shoot whatever is furthest along.",
    tags: ["Game", "Grids"],
    shows: "Game states, a grid you build on, waves from data, and a HUD.",
    controls: [["Click", "Build a tower on the grass"]],
    guide: { title: "Build it with the tower defense guide", href: "/docs/guides/tower-defense/" },
  },
  {
    slug: "reef",
    name: "Reef",
    folder: "Reef",
    image: "reef",
    summary: "6,240 fish school over a coral reef under shafts of light.",
    about: "6,240 schooling fish, each one an entity, over a coral reef with water and a stats panel.",
    tags: ["Rendering"],
    shows: "Thousands of entities updated every tick, water and a stats panel.",
  },
  {
    slug: "cannonball",
    name: "Cannonball",
    folder: "Cannonball",
    image: "cannonball",
    summary: "A stuntman fired from a cannon goes limp at the first hard hit, then gets up.",
    about:
      "A human cannonball. A stuntman is fired from a cannon, goes limp at the first hard hit, tumbles through a wall of crates and hay bales, then gets up where they land.",
    tags: ["Physics", "Animation"],
    shows: "Ragdolls, get-up clips, crashes and screen effects.",
    controls: [["D", "Show the ragdoll's bodies"]],
  },
  {
    slug: "hamlet",
    name: "Hamlet",
    folder: "Hamlet",
    image: "hamlet",
    summary: "A village on a hill, made from a seed, through a day that lasts two minutes.",
    about:
      "A village on a hill made from the seed, through a two-minute day. The sun and sky move, and at dusk lamps and windows light up, about 200 lights in all.",
    tags: ["Rendering", "Lighting"],
    shows: "A physical sky, a day cycle, baked and live lighting, and many small lights.",
    controls: [
      ["R", "A new village"],
      ["1 2 3", "Switch the lighting"],
    ],
  },
  {
    slug: "crypt",
    name: "Crypt",
    folder: "Crypt",
    image: "crypt",
    summary: "A stone hall lit only by fire, with about 150 lights a frame.",
    about:
      "A stone hall lit only by fire: torches casting shadows, brass candelabras, a lantern's beam and 126 candles.",
    tags: ["Lighting"],
    shows: "Many shadowed lights, flicker, fog and baked bounce light.",
  },
  {
    slug: "alley",
    name: "Alley",
    folder: "Alley",
    image: "alley",
    summary: "Paper lanterns and neon reflected in a rain-soaked Japanese alley.",
    about:
      "Cherry petals drift past a bicycle outside an izakaya. Rain ripples across the paving and the shop curtain stirs in the breeze. Press P for a slow camera move down the street.",
    tags: ["Rendering", "Lighting", "Physics"],
    shows: "Planar reflections, material graphs, GPU particles and cloth simulation.",
    controls: [["P", "Move the camera in or back out"]],
  },
  {
    slug: "courtyard",
    name: "Courtyard",
    folder: "Courtyard",
    image: "courtyard",
    summary: "Bricks, mud, rust and whitewash as material graphs, cooked at build time.",
    about:
      "Bricks, flagstones, dirt, wood, leather and rusty metal made in code as material graphs, on a courtyard modelled in Blender.",
    tags: ["Rendering"],
    shows: "Material graphs, decals, fog and auto exposure.",
    controls: [
      ["M", "Plain clay materials"],
      ["F", "Fog"],
      ["D", "Decals"],
    ],
  },
  {
    slug: "archer",
    name: "The Clearing",
    folder: "Archer",
    image: "archer",
    summary: "A 17-second film: an archer shoots, dodges, leaps and dives, all one cutscene.",
    about:
      "A short film. Erika, an archer, shoots a straw dummy, dodges, runs and leaps onto a boulder, shoots another in slow motion, and dives off. The whole thing is one cutscene.",
    tags: ["Animation"],
    shows: "Cutscenes, slow motion, root motion, a sky and a forest clearing.",
  },
  {
    slug: "gallery",
    name: "Gallery",
    folder: "Gallery",
    image: "gallery",
    summary: "Plaster rooms that show what each kind of light adds to the picture.",
    about:
      "Plaster rooms along a sunlit colonnade: a bust between a red wall and a blue one, a bronze whale under a skylight, a lamp room and a candlelit chapel.",
    tags: ["Lighting"],
    shows: "Live and baked lighting side by side, and reflection probes.",
    controls: [
      ["1 2 3", "Live, baked, or direct light only"],
      ["F", "Fly it yourself"],
    ],
  },
  {
    slug: "transitions",
    name: "Transitions",
    folder: "Transitions",
    image: "transitions",
    summary: "Fades, wipes, dissolves and irises in one small plaza, with a showreel.",
    about:
      "Every transition in one small plaza. It opens with a showreel, then the number keys move to the next station, each with its own transition.",
    tags: ["Rendering"],
    shows: "Fades, dissolves, wipes, irises and camera blends.",
    controls: [
      ["1 – 6", "Move to a station with its own transition"],
      ["Space", "The showreel again"],
    ],
  },
  {
    slug: "glass",
    name: "Glass",
    folder: "Glass",
    image: "glass",
    summary: "Clear, tinted and frosted glass, side by side.",
    about: "Clear, frosted and tinted panes and glass balls that bend the room, with dust between them.",
    tags: ["Rendering"],
    shows: "Refraction, frosted glass and tinted glass.",
  },
  {
    slug: "wax",
    name: "Wax",
    folder: "Wax",
    image: "wax",
    summary: "Light passing through wax and soft things.",
    about: "Skin, candle wax and jade with subsurface scattering, each beside a plain twin under a hard light.",
    tags: ["Rendering"],
    shows: "Subsurface scattering.",
  },
  {
    slug: "storybook",
    name: "Storybook",
    folder: "Storybook",
    image: "storybook",
    summary: "Every interface element Super has, each on its own page.",
    about: "Every built-in interface element on its own page, in dark, light and textured themes.",
    tags: ["UI"],
    shows: "Menus, controls, themes, prompts and game feel.",
  },
  {
    slug: "tiles",
    name: "Tiles",
    folder: "Tiles",
    image: "tile-maps",
    summary: "Square dungeons and hex islands painted from JSON levels.",
    about:
      "Tile maps loaded from JSON levels: a dungeon whose walls join up as they're painted, and a hex island whose coast faces the sea.",
    tags: ["Grids"],
    shows: "Square and hex tile maps from JSON.",
  },
  {
    slug: "shapes",
    name: "Shapes",
    folder: "Shapes",
    image: "shapes",
    summary: "Every built-in model, lit and shaded.",
    about: "Every built-in shape, and shapes made in code with Shapes.",
    tags: ["Rendering"],
    shows: "The built-in shapes and making meshes in code.",
  },
];

// The big picture at the top of the examples page.
export const featured = ["reef", "crypt", "hamlet", "skylark"];

export const filters = ["All", "Game", "Rendering", "Lighting", "Physics", "Animation", "UI", "Grids"];

export function findExample(slug: string): Example | undefined {
  return examples.find((example) => example.slug === slug);
}
