import Link from "next/link";
import { HeroVideo } from "@/components/HeroVideo";
import { CopyIcon } from "@/components/icons";
import { agentPrompt, jsonCode, testCode, worldCode } from "@/lib/homeCode";
import { github } from "@/lib/site";

const systems: [string, string, string][] = [
  ["Rendering", "Lights, shadows, skies, fog, water and post effects", "rendering"],
  ["Materials", "Surfaces written in C#, cooked into textures", "materials"],
  ["Physics", "Bodies, characters, triggers, rays and ragdolls", "physics"],
  ["Animation", "Rigged models, clips, blends and root motion", "animation"],
  ["Audio", "Sounds, music, channels and ambiences", "audio"],
  ["Interfaces", "Menus, HUDs and controls, with themes", "interfaces"],
  ["Input", "Actions and bindings for keys, mouse and gamepads", "input"],
  ["States", "Menus, levels and loading screens", "states"],
  ["Cameras", "Helpers, transitions and clicking on things", "cameras"],
  ["Cutscenes", "Shots, moments and slow motion", "cutscenes"],
  ["Grids", "Square and hex maps for building and tactics", "grids"],
  ["Saves", "Slots of JSON, plus per-player settings", "saves"],
  ["Splines", "Rails, roads and patrol paths", "splines"],
  ["Tweens", "Easings and curves", "tweens"],
  ["Debug drawing", "Lines, shapes and labels in the world", "debugging"],
  ["Profiling", "Where every frame's time went", "profiling"],
];

const reel: [string, string][] = [
  ["crypt", "crypt"],
  ["skylark-hero", "skylark"],
  ["alley", "alley"],
  ["courtyard", "courtyard"],
  ["cannonball", "cannonball"],
  ["hamlet", "hamlet"],
  ["storybook", "storybook"],
];

function Pane({ file, code, children }: { file: string; code?: string; children?: React.ReactNode }) {
  return (
    <div className="pane">
      <div className="bar">
        <i />
        <i />
        <i />
        <span>{file}</span>
      </div>
      {code && <pre dangerouslySetInnerHTML={{ __html: code }} />}
      {children}
    </div>
  );
}

export default function Home() {
  return (
    <main>
      <section className="hero band">
        <HeroVideo />
        <div className="in">
          <div>
            <span className="eye">A C# game engine</span>
            <h1 className="disp">
              Supercharge
              <br />
              your game
            </h1>
          </div>
          <div className="low">
            <div>
              <p className="sub">
                An engine you use as a library, built to make games fast. Plain C#, an ECS world, and every part of it runs
                headless, so you and your agent can test what you build.
              </p>
              <div className="ctas">
                <Link className="btn go" href="/docs/getting-started/">
                  Get started <span className="ar">→</span>
                </Link>
                <div className="install">
                  <span className="p">$</span>dotnet add package Super
                  <button type="button" data-copy="dotnet add package Super" aria-label="Copy" title="Copy">
                    <CopyIcon />
                  </button>
                </div>
              </div>
            </div>
            <Link className="caption" href="/play/reef/">
              <span className="pl" />
              Reef, made with Super. Play it in your browser
            </Link>
          </div>
        </div>
      </section>

      <section className="band" style={{ paddingBlock: "0 clamp(48px,6vw,88px)" }}>
        <div className="pillars">
          <div>
            <b>Just C#</b>
            <span>A NuGet package on .NET 10. No editor, no scene files, no build step of its own.</span>
          </div>
          <div>
            <b>ECS at the core</b>
            <span>Entities, components and systems you call in the order you write them.</span>
          </div>
          <div>
            <b>Headless everything</b>
            <span>Run the whole game in a test, with no window and no GPU.</span>
          </div>
          <div>
            <b>Desktop and web</b>
            <span>Windows, macOS and the browser from the same project.</span>
          </div>
        </div>
      </section>

      <section className="band sep">
        <div className="wrap row">
          <div className="glow" style={{ width: 460, height: 460, background: "var(--violet)", right: -120, top: 0 }} />
          <div className="copy">
            <span className="eye">The world</span>
            <h2 className="disp">An ECS world you can read top to bottom</h2>
            <p className="lede">
              Spawn entities from plain records, query them, and split the work into systems. Nothing runs on its own: your{" "}
              <code>Update</code> calls each system in the order you wrote, so pausing is skipping a call.
            </p>
            <div className="stats">
              <div>
                <b>39 ns</b>
                <span>to spawn an entity</span>
              </div>
              <div>
                <b>0</b>
                <span>hidden schedulers</span>
              </div>
              <div>
                <b>0</b>
                <span>global state</span>
              </div>
            </div>
          </div>
          <Pane file="Outpost.cs" code={worldCode} />
        </div>
      </section>

      <section className="band sep">
        <div className="wrap row flip">
          <div className="copy">
            <span className="eye">Testing</span>
            <h2 className="disp">Play your game inside a unit test</h2>
            <p className="lede">
              <code>HeadlessGame</code> runs the real game loop with no window. Press buttons, step ticks, then check the states,
              the world and every piece of text on screen.
            </p>
            <ul className="points">
              <li>
                <b>Seeds replay exactly.</b> One seed and one tick number reproduce a bug every time.
              </li>
              <li>
                <b>
                  <code>run.ShownText</code>
                </b>{" "}
                gives every label and where it landed, with real layout and fonts.
              </li>
              <li>
                <b>
                  <code>run.Drawn</code>
                </b>{" "}
                gives every model, transform and mesh the game described.
              </li>
              <li>
                <b>Invariants</b> are checked on every tick, across many seeds.
              </li>
            </ul>
          </div>
          <Pane file="RoomsTests.cs" code={testCode}>
            <div className="term" style={{ borderTop: "1px solid var(--line)" }}>
              <span className="c">$</span> dotnet test
              <br />
              <span className="ok">Passed!</span> 42 passed, 0 failed <span className="c">(sample)</span>
            </div>
          </Pane>
        </div>
      </section>

      <section className="band sep">
        <div className="wrap row">
          <div className="copy">
            <span className="eye">Built for agents</span>
            <h2 className="disp">Your agent can see what it made</h2>
            <p className="lede">
              Every game takes the same flags. Fix the seed, step to a tick, and save the renderer&apos;s own frame. An agent
              checks its work the way you would, without a person at the mouse.
            </p>
            <ul className="points">
              <li>
                <b>
                  <code>--screenshot</code> and <code>--record</code>
                </b>{" "}
                save stills and video straight from the renderer.
              </li>
              <li>
                <b>Played input</b> drives the game to the moment you want to see.
              </li>
              <li>
                <b>
                  <code>--profile</code>
                </b>{" "}
                reports where the frame time went, as plain text.
              </li>
            </ul>
          </div>
          <Pane file="terminal">
            <div className="term">
              <span className="c">$</span> dotnet run -- --seed 7 --ticks 120 --screenshot shots/hop.png
              <br />
              <span className="ok">Saved</span> shots/hop.png
            </div>
            <div className="shotpair">
              <img src="/media/skylark-hero.webp" alt="The screenshot: Skylark's bird on a crate, mid-level" />
            </div>
          </Pane>
        </div>
      </section>

      <section className="band sep">
        <div className="wrap row flip">
          <div className="copy">
            <span className="eye">The loop</span>
            <h2 className="disp">Change it while it runs</h2>
            <p className="lede">
              Edit code under <code>dotnet watch</code> and the running game picks it up. Game data lives in JSON with schemas
              your editor reads, and a mistake comes back as <code>file:line</code>, not a crash ten minutes later.
            </p>
            <ul className="points">
              <li>
                <b>Hot reload</b> for code through <code>dotnet watch</code>.
              </li>
              <li>
                <b>Content is cooked</b> into fast formats when the game builds.
              </li>
              <li>
                <b>States</b> for menus, levels and loading screens, with nothing to register.
              </li>
            </ul>
          </div>
          <Pane file="content/towers.json" code={jsonCode}>
            <div className="term" style={{ borderTop: "1px solid var(--line)" }}>
              <span className="c">ContentException:</span>
              <br />
              content/towers.json:3: cost must be a number, got &quot;fifty&quot;
            </div>
          </Pane>
        </div>
      </section>

      <section className="band sep">
        <div className="wrap">
          <div className="glow" style={{ width: 520, height: 520, background: "var(--violet)", left: -200, top: 40 }} />
          <span className="eye">In the box</span>
          <h2 className="disp">Everything else a game needs</h2>
          <div className="index">
            {systems.map(([name, what, page]) => (
              <Link key={name} href={`/docs/${page}/`}>
                <b>{name}</b>
                <span>{what}</span>
              </Link>
            ))}
          </div>
        </div>
      </section>

      <section className="band sep">
        <div className="wrap">
          <div style={{ display: "flex", justifyContent: "space-between", alignItems: "end", gap: 24, flexWrap: "wrap" }}>
            <div>
              <span className="eye">Examples</span>
              <h2 className="disp">See it running</h2>
            </div>
            <Link className="link" href="/examples/">
              Play the examples in your browser →
            </Link>
          </div>
          <div className="reel">
            {reel.map(([image, slug]) => (
              <Link key={slug} href={`/play/${slug}/`}>
                <img loading="lazy" src={`/media/${image}.webp`} alt="" />
              </Link>
            ))}
          </div>
        </div>
      </section>

      <section className="band sep">
        <div className="wrap row">
          <div className="copy">
            <span className="eye">Quick start</span>
            <h2 className="disp">Hand this to your agent</h2>
            <p className="lede">
              Paste it into Claude Code, Codex or any coding agent in an empty folder. You get a game, a test that runs it, and a
              screenshot the agent took itself.
            </p>
          </div>
          <div className="prompt">
            <button className="btn" type="button" data-copy="prompt" style={{ height: 30, fontSize: 12.5, padding: "0 10px" }}>
              Copy
            </button>
            <pre dangerouslySetInnerHTML={{ __html: agentPrompt }} />
          </div>
        </div>
      </section>

      <section className="band end">
        <div className="wrap">
          <h2 className="disp">Supercharge your game</h2>
          <div className="ctas">
            <Link className="btn go" href="/docs/getting-started/">
              Get started <span className="ar">→</span>
            </Link>
            <a className="btn" href={github}>
              Star on GitHub
            </a>
          </div>
        </div>
      </section>
    </main>
  );
}
