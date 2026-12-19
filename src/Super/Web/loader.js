// Starts a Super game in the page: asks for the WebGPU device, loads the .NET runtime with a progress bar, runs the
// game's Main with the query string as its arguments, and once Game.Run calls start, feeds it frames and the page's
// input. See docs/web.md.
import { dotnet } from './_framework/dotnet.js';
import * as audio from './audio.js';
import * as gpu from './gpu.js';

const canvas = document.getElementById('game');
const loading = document.getElementById('loading');
const message = document.getElementById('message');
const fill = document.getElementById('fill');

// Read by the page, not the game: ?frames=timer drives frames from a timer, which a hidden tab needs, and
// ?shot=/path&ticks=60 plays 60 ticks, then posts the canvas as a PNG to /path instead of playing on.
const query = new URLSearchParams(location.search);
const useTimer = query.get('frames') === 'timer';
const shot = query.get('shot');
const pageOptions = new Set(shot === null ? ['frames', 'size'] : ['frames', 'size', 'shot', 'ticks']);

// ?listen=/path&seconds=8 plays for 8 seconds, then posts what the sound did to /path as JSON: window.superAudio
// halfway through and at the end, so a test can tell the sound kept up once the game had loaded.
const listen = query.get('listen');
if (listen !== null) {
  pageOptions.add('listen');
  pageOptions.add('seconds');
}

// ?check=/path&warmup=8&seconds=8 plays for 8 seconds after the first frame, then 8 more, then posts a report to /path
// as JSON: every error and warning the page logged, the frames played in the last 8 seconds, their times and a PNG of
// the canvas, so a test can tell the game started, drew and kept up. The warm-up lets the browser compile the
// pipelines, which it does as each is first drawn with, and the light probes settle. A failure posts the report at
// once, with the failure among the errors.
const check = query.get('check');
const checkSeconds = Number(query.get('seconds') ?? 8);
const checkWarmup = Number(query.get('warmup') ?? 0);
const said = { errors: [], warnings: [] };
if (check !== null) {
  pageOptions.add('check');
  pageOptions.add('seconds');
  pageOptions.add('warmup');

  // Hooked before the runtime starts, as it keeps the console's functions it finds then.
  for (const [level, list] of [['error', said.errors], ['warn', said.warnings]]) {
    const log = console[level].bind(console);
    console[level] = (...parts) => {
      if (list.length < 50) {
        list.push(parts.map(part => String(part?.stack ?? part?.message ?? part)).join(' '));
      }

      log(...parts);
    };
  }

  window.addEventListener('error', event => said.errors.push(`Uncaught: ${event.message}`));
  window.addEventListener('unhandledrejection', event => said.errors.push(`Unhandled rejection: ${event.reason?.message ?? event.reason}`));
}

// ?gpu-without=rg11b10ufloat-renderable,texture-compression-bc treats those WebGPU features as missing from the
// adapter, so a test reaches the fallbacks, or the sentence a missing required one gets, on any GPU.
const gpuWithout = new Set((query.get('gpu-without') ?? '').split(',').filter(feature => feature));
pageOptions.add('gpu-without');

// ?size=640x360 holds the canvas at that many of its own pixels instead of filling the page, as --size does a window.
const size = /^(\d+)x(\d+)$/.exec(query.get('size') ?? '');
if (size) {
  const scale = window.devicePixelRatio || 1;
  canvas.style.width = `${Number(size[1]) / scale}px`;
  canvas.style.height = `${Number(size[2]) / scale}px`;
}

// For measuring from the console or a test: frames run, the average time .NET spent in each, and how long after the
// page began loading the first frame was done.
const stats = { frames: 0, frameMs: 0, firstFrameMs: null };
window.superStats = stats;

let failed = false;

function fail(error) {
  failed = true;
  console.error(error);
  message.textContent = String(error?.message ?? error);
  loading.classList.remove('done');
  loading.classList.add('failed');

  // Whoever waits for the shot gets the reason instead of waiting on.
  const waiting = shot ?? listen;
  if (waiting !== null) {
    fetch(waiting, { method: 'POST', body: message.textContent, headers: { 'Content-Type': 'text/plain' } }).catch(() => {});
  }

  if (check !== null) {
    postCheck(null);
  }
}

// The time between one frame and the next, and the time .NET spent in each, for the check's report, from the frames
// after the warm-up.
const checked = { gaps: [], spent: [], last: null, first: null, started: null, posted: false };

// Notes a frame, and says whether the check has played long enough.
function noteFrame(time, spent) {
  checked.first ??= time;
  if (time - checked.first < checkWarmup * 1000) {
    return false;
  }

  if (checked.last !== null) {
    checked.gaps.push(time - checked.last);
  }

  checked.last = time;
  checked.started ??= time;
  checked.spent.push(spent);
  return time - checked.started >= checkSeconds * 1000;
}

// Posts the check's report, with the canvas as a PNG when there is one. Called straight after a frame is rendered, as a
// WebGPU canvas reads as blank once the browser has shown it.
function postCheck(png) {
  if (checked.posted) {
    return;
  }

  checked.posted = true;
  const send = picture => {
    const body = JSON.stringify({
      failed,
      errors: said.errors,
      warnings: said.warnings,
      gpuErrors: window.superGpuErrors ?? [],
      frames: checked.spent.length,
      firstFrameMs: stats.firstFrameMs,
      gaps: checked.gaps,
      spent: checked.spent,
      width: canvas.width,
      height: canvas.height,
      picture,
    });
    fetch(check, { method: 'POST', body, headers: { 'Content-Type': 'application/json' } }).catch(() => {});
  };

  if (png === null) {
    send(null);
    return;
  }

  const reader = new FileReader();
  reader.onload = () => send(String(reader.result).split(',')[1] ?? null);
  reader.onerror = () => send(null);
  reader.readAsDataURL(png);
}

// Posts the sound's numbers halfway through the listen and at its end.
function listenFor(path, seconds) {
  let halfway = null;
  setTimeout(() => {
    halfway = { ...window.superAudio };
  }, (seconds * 1000) / 2);
  setTimeout(() => {
    if (failed) {
      return;
    }

    const body = JSON.stringify({
      halfway,
      end: { ...window.superAudio },
      frames: stats.frames,
      frameMs: stats.frameMs,
      firstFrameMs: stats.firstFrameMs,
    });
    fetch(path, { method: 'POST', body, headers: { 'Content-Type': 'application/json' } }).catch(fail);
  }, seconds * 1000);
}

// ?seed=3&log-input becomes --seed 3 --log-input.
function gameArguments() {
  const args = [];
  for (const [name, value] of query) {
    if (pageOptions.has(name)) {
      continue;
    }

    args.push(`--${name}`);
    if (value !== '') {
      args.push(value);
    }
  }

  return args;
}

// The standard mapping's button for each GamepadButton, in that enum's order: South, East, West, North, the bumpers,
// Back, Start, Guide, the stick buttons, then the d-pad up, right, down and left.
const standardButtons = [0, 1, 2, 3, 4, 5, 8, 9, 16, 10, 11, 12, 15, 13, 14];

// Keys the browser keeps: reload, full screen and the developer tools, and anything held with Control or Command. The
// Control and Command keys themselves reach the game, though their own keydown already says they are held.
function browserKeeps(event) {
  const modifier = event.code.startsWith('Control') || event.code.startsWith('Meta');
  const chord = !modifier && (event.ctrlKey || event.metaKey);
  return chord || event.code === 'F5' || event.code === 'F11' || event.code === 'F12';
}

// A page in another page's frame, as on itch.io, gets no keys until the player clicks into it, and no sound until then
// either. Until that click the game plays on behind a cover that says so; the click that lifts it doesn't reach the
// game. A page of its own takes the keys at once. Focusing the canvas from a frame would scroll the page around it.
function coverUntilClicked() {
  if (window.self === window.top || document.hasFocus()) {
    canvas.focus();
    return;
  }

  const play = document.getElementById('play');
  play.textContent = window.matchMedia('(pointer: coarse)').matches ? 'Tap to play' : 'Click to play';
  play.hidden = false;
  play.addEventListener('click', () => {
    play.hidden = true;
    canvas.focus({ preventScroll: true });
  });
  window.addEventListener('focus', () => {
    play.hidden = true;
  }, { once: true });
}

function start(exports) {
  const web = exports.Super.WebExports;
  const dom = exports.Super.DomExports;
  const pad = exports.Super.GamepadExports;

  loading.classList.add('done');
  coverUntilClicked();

  const resize = () => {
    const scale = window.devicePixelRatio || 1;
    const width = Math.max(1, Math.round(canvas.clientWidth * scale));
    const height = Math.max(1, Math.round(canvas.clientHeight * scale));
    if (canvas.width !== width || canvas.height !== height) {
      canvas.width = width;
      canvas.height = height;
    }

    web.Resized(width, height);
  };
  new ResizeObserver(resize).observe(canvas);
  resize();

  // Positions in the canvas's own pixels, which are the game's. While the pointer is locked it stays put, so the
  // mouse's position goes on from where it was by how far the mouse moved, as a window's does with its cursor captured.
  const touchAt = event => {
    const scale = window.devicePixelRatio || 1;
    return [event.offsetX * scale, event.offsetY * scale];
  };
  let mouseX = 0;
  let mouseY = 0;
  const mouseAt = event => {
    const scale = window.devicePixelRatio || 1;
    if (document.pointerLockElement === canvas) {
      mouseX += event.movementX * scale;
      mouseY += event.movementY * scale;
    } else {
      mouseX = event.offsetX * scale;
      mouseY = event.offsetY * scale;
    }

    return [mouseX, mouseY];
  };

  window.addEventListener('keydown', event => {
    if (browserKeeps(event)) {
      return;
    }

    event.preventDefault();
    lockPointer();
    dom.KeyDown(event.code, event.repeat);
    if (event.key.length === 1) {
      dom.Typed(event.key);
    }
  });
  window.addEventListener('keyup', event => {
    if (!browserKeeps(event)) {
      event.preventDefault();
    }

    dom.KeyUp(event.code);
  });

  // A pointerdown comes only for the first button and a pointerup only for the last, so the game gets the buttons held
  // whenever they change, and works out which went down or up.
  let mouseButtons = 0;
  const buttonsChanged = event => {
    if (event.buttons !== mouseButtons) {
      mouseButtons = event.buttons;
      dom.MouseButtons(mouseButtons);
    }
  };

  canvas.addEventListener('pointerdown', event => {
    canvas.focus();
    lockPointer();
    if (event.pointerType === 'touch') {
      dom.TouchDown(event.pointerId, ...touchAt(event));
    } else {
      dom.MouseMoved(...mouseAt(event));
      buttonsChanged(event);
    }

    // Keeps the moves and the release coming when the pointer leaves the canvas. A pointer that is gone by now
    // can't be captured, which costs only that.
    try {
      canvas.setPointerCapture(event.pointerId);
    } catch {
      // Nothing to keep.
    }
  });
  canvas.addEventListener('pointermove', event => {
    if (event.pointerType === 'touch') {
      dom.TouchMoved(event.pointerId, ...touchAt(event));
    } else {
      dom.MouseMoved(...mouseAt(event));
      buttonsChanged(event);
    }
  });
  canvas.addEventListener('pointerup', event => {
    if (event.pointerType === 'touch') {
      dom.TouchUp(event.pointerId);
    } else {
      buttonsChanged(event);
    }
  });
  canvas.addEventListener('pointercancel', event => {
    if (event.pointerType === 'touch') {
      dom.TouchCancelled(event.pointerId);
    }
  });
  canvas.addEventListener('pointerleave', event => {
    if (event.pointerType !== 'touch') {
      dom.MouseLeft();
    }
  });
  canvas.addEventListener('contextmenu', event => event.preventDefault());
  canvas.addEventListener('wheel', event => {
    event.preventDefault();
    dom.Wheel(event.deltaY, event.deltaMode);
  }, { passive: false });

  window.addEventListener('focus', () => dom.FocusChanged(true));
  window.addEventListener('blur', () => {
    // The game lets go of every button when focus goes, so the next press is a change again.
    mouseButtons = 0;
    dom.FocusChanged(false);
  });
  document.addEventListener('visibilitychange', () => {
    if (document.hidden) {
      web.Hidden();
    } else {
      web.Shown();
    }
  });

  // The full screen button shows for two seconds whenever the mouse moves over the page. It stays away while the game
  // has the mouse locked, once the page is full screen, and where the page may not go full screen, such as in a frame
  // that doesn't allow it. Escape leaves full screen, as the browser says.
  const fullscreen = document.getElementById('fullscreen');
  let fade = 0;
  const offerFullscreen = () => {
    fullscreen.hidden = !document.fullscreenEnabled || document.fullscreenElement !== null || document.pointerLockElement === canvas;
    fullscreen.classList.add('shown');
    clearTimeout(fade);
    fade = setTimeout(() => fullscreen.classList.remove('shown'), 2000);
  };
  fullscreen.addEventListener('click', () => {
    document.documentElement.requestFullscreen?.().catch(() => {});
    canvas.focus();
  });
  window.addEventListener('pointermove', offerFullscreen);
  document.addEventListener('fullscreenchange', offerFullscreen);
  document.addEventListener('pointerlockchange', offerFullscreen);

  let padName = null;
  const pollGamepad = () => {
    const gamepad = navigator.getGamepads?.().find(candidate => candidate && candidate.connected) ?? null;
    const name = gamepad?.id ?? null;
    if (name !== padName) {
      padName = name;
      pad.Named(name);
    }

    if (gamepad === null) {
      pad.Sticks(0, 0, 0, 0);
      pad.Polled(false, 0, -1, -1);
      return;
    }

    const axis = index => gamepad.axes[index] ?? 0;
    const pressed = index => gamepad.buttons[index]?.pressed ?? false;
    const trigger = index => (gamepad.buttons[index]?.value ?? 0) * 2 - 1;
    let bits = 0;
    standardButtons.forEach((standard, bit) => {
      if (pressed(standard)) {
        bits |= 1 << bit;
      }
    });

    pad.Sticks(axis(0), axis(1), axis(2), axis(3));
    pad.Polled(true, bits, trigger(6), trigger(7));
  };

  if (shot !== null) {
    takeShot(web, shot, Number(query.get('ticks') ?? 0));
    return;
  }

  const next = () => {
    if (useTimer) {
      setTimeout(() => frame(performance.now()), 16);
    } else {
      requestAnimationFrame(frame);
    }
  };

  const frame = time => {
    if (failed) {
      return;
    }

    // The GPU is still drawing two frames, so this one waits for the next tick; the game's clock catches up then.
    if (gpu.behind()) {
      next();
      return;
    }

    try {
      const before = performance.now();
      pollGamepad();
      web.Frame(time);
      gpu.frameSent();
      const spent = performance.now() - before;
      stats.frames++;
      stats.firstFrameMs ??= performance.now();
      stats.frameMs += (spent - stats.frameMs) / Math.min(stats.frames, 60);
      if (check !== null) {
        if (noteFrame(time, spent)) {
          canvas.toBlob(postCheck, 'image/png');
          return;
        }
      }
    } catch (error) {
      fail(error);
      return;
    }

    next();
  };

  if (useTimer) {
    setTimeout(() => frame(performance.now()), 0);
  } else {
    requestAnimationFrame(frame);
  }

  if (listen !== null) {
    listenFor(listen, Number(query.get('seconds') ?? 8));
  }
}

// Plays the ticks and renders until the picture settles, then posts the canvas as a PNG. The canvas is read in the same
// task as the frames were rendered, before the browser shows it: the shot's promise settles straight after its last
// frame, and an await goes on in the same task. A failure posts its message to the path instead.
async function takeShot(web, path, ticks) {
  try {
    await web.Shot(ticks);
  } catch (error) {
    fail(error);
    return;
  }

  canvas.toBlob(png => {
    // WebGPU says what it refused after the fact. A shot with a refusal in it shows less than it should, so it fails.
    const refused = window.superGpuErrors ?? [];
    if (refused.length > 0) {
      fail(new Error(`WebGPU refused ${refused.length} calls. The first: ${refused[0]}`));
      return;
    }

    fetch(path, { method: 'POST', body: png, headers: { 'Content-Type': 'image/png' } }).catch(fail);
  }, 'image/png');
}

// The game's user data, kept in localStorage under keys such as super/skylark/Records.json. A browser can refuse
// localStorage, in a private window or a full one, and then the game keeps what it saves only until the page closes.
let storageRefused = false;

function refuseStorage(error) {
  if (!storageRefused) {
    storageRefused = true;
    console.warn(`The browser won't keep this game's user data, so it lasts only until the page closes: ${error?.message ?? error}`);
  }
}

const storage = {
  // Every kept file of one game, as name, text, name, text.
  kept: prefix => {
    const pairs = [];
    try {
      for (let i = 0; i < localStorage.length; i++) {
        const key = localStorage.key(i);
        if (key.startsWith(prefix)) {
          pairs.push(key.slice(prefix.length), localStorage.getItem(key));
        }
      }
    } catch (error) {
      refuseStorage(error);
    }

    return pairs;
  },
  keep: (key, text) => {
    try {
      localStorage.setItem(key, text);
    } catch (error) {
      refuseStorage(error);
    }
  },
  forget: key => {
    try {
      localStorage.removeItem(key);
    } catch (error) {
      refuseStorage(error);
    }
  },
};

// Cooked objects the game fetches as it needs them, through HttpSource and BrowserCacheSource. A missing object is null,
// so the game tries its next source; any other failure throws, and the game shows it as content that failed to load.
// Cache Storage exists only on a secure page, so without it the cache simply has nothing.
// Packs by address: a promise of the whole pack as a blob when its server doesn't answer ranges, and of null when it does.
const wholePacks = new Map();

// Asks for a part of a pack. Gives the part, or the whole pack when that is what the server sent, or says it's missing.
async function askPack(address, offset, stored) {
  if (stored === 0) {
    return { part: new Blob([]) };
  }

  const response = await fetch(address, { headers: { Range: `bytes=${offset}-${offset + stored - 1}` } });
  if (response.status === 404) {
    return { missing: true };
  }

  if (!response.ok) {
    throw new Error(`${address} answered ${response.status} ${response.statusText}`);
  }

  const blob = await response.blob();
  return response.status === 206 ? { part: blob } : { whole: blob };
}

// A part of a pack as a blob, or null when the server has no such pack.
async function packPart(address, offset, stored) {
  const known = wholePacks.get(address);
  let answer;
  if (known) {
    const pack = await known;
    answer = pack ? { whole: pack } : await askPack(address, offset, stored);
  } else {
    const first = askPack(address, offset, stored);
    const kept = first.then(got => got.whole ?? null);
    // A failed first request is asked again by the next object, and its failure is reported by this one.
    kept.catch(() => wholePacks.delete(address));
    wholePacks.set(address, kept);
    answer = await first;
  }

  if (answer.missing) {
    return null;
  }

  return answer.whole ? answer.whole.slice(offset, offset + stored) : answer.part;
}

const contentFetch = {
  fetchObject: async (address, forbiddenIsMissing) => {
    const response = await fetch(address);
    if (response.status === 404 || (forbiddenIsMissing && response.status === 403)) {
      return null;
    }

    if (!response.ok) {
      throw new Error(`${address} answered ${response.status} ${response.statusText}`);
    }

    return new Uint8Array(await response.arrayBuffer());
  },
  // One object out of a pack file: its bytes are asked for with a Range request, and inflated here when the pack
  // stores them deflated. The first request to a pack shows whether its server answers ranges, and the others wait
  // for it. A server that answers with the whole pack gets asked once: the pack is kept as a blob, which the browser
  // may keep on disk, and every object is cut from it.
  fetchPacked: async (address, offset, stored, deflated) => {
    const part = await packPart(address, offset, stored);
    if (!part) {
      return null;
    }

    if (part.size !== stored) {
      throw new Error(`${address} gave ${part.size} bytes at ${offset} where ${stored} were asked for`);
    }

    const bytes = deflated ? part.stream().pipeThrough(new DecompressionStream('deflate-raw')) : part.stream();
    return new Uint8Array(await new Response(bytes).arrayBuffer());
  },
  cachedObject: async (cache, key) => {
    if (!('caches' in self)) {
      return null;
    }

    try {
      const response = await (await caches.open(cache)).match(key);
      return response ? new Uint8Array(await response.arrayBuffer()) : null;
    } catch (error) {
      console.warn(`The browser's cache couldn't be read, so ${key} is fetched instead: ${error?.message ?? error}`);
      return null;
    }
  },
  // The view into .NET's memory lasts only for this call, so the bytes are copied before the cache is written.
  keepObject: (cache, key, view) => {
    if (!('caches' in self)) {
      return;
    }

    const bytes = view.slice();
    caches.open(cache)
      .then(opened => opened.put(key, new Response(bytes, { headers: { 'Content-Type': 'application/octet-stream' } })))
      .catch(error => console.warn(`The browser wouldn't keep ${key}, so it is fetched again next time: ${error?.message ?? error}`));
  },
  copyObject: (array, view) => view.set(array),
};

// The cursor as the game asks: 0 the arrow, 1 hidden, 2 hidden and locked for looking around. A browser locks the
// pointer only just after the player clicks or presses a key, so a lock that's refused is asked for again with the
// next click, as is one the player let go of with Escape.
let wantsLock = false;

function lockPointer() {
  if (!wantsLock || document.pointerLockElement === canvas || !canvas.requestPointerLock) {
    return;
  }

  // Unadjusted movement is the mouse itself, without the system's acceleration, as raw motion is on the desktop.
  // A browser without it refuses the option, and gets asked again without it.
  try {
    canvas.requestPointerLock({ unadjustedMovement: true })?.catch?.(error => {
      if (error?.name === 'NotSupportedError') {
        canvas.requestPointerLock()?.catch?.(() => {});
      }
    });
  } catch {
    // Refused at once; the next click asks again.
  }
}

function cursor(mode) {
  wantsLock = mode === 2;
  canvas.style.cursor = mode === 0 ? '' : 'none';
  if (wantsLock) {
    lockPointer();
  } else if (document.pointerLockElement === canvas) {
    document.exitPointerLock();
  }
}

// What the renderer needs from WebGPU beyond the core: the block-compressed formats the cook writes. Without it the game
// can't start, so the page says so.
const required = ['texture-compression-bc'];

// What the renderer uses when the adapter has it and does without otherwise, as GpuAbilities says: rendering into
// rg11b10ufloat, without which the ambient occlusion's bounce light is drawn into rgba16float.
const optional = ['rg11b10ufloat-renderable'];

// The device the game draws with, asked for before the game starts, as the renderer can't wait for it.
async function requestDevice() {
  const adapter = await navigator.gpu?.requestAdapter({ powerPreference: 'high-performance' });
  if (!adapter) {
    throw new Error('This browser has no WebGPU, which the game draws with. Try a recent Chrome, Edge or Safari.');
  }

  const has = feature => adapter.features.has(feature) && !gpuWithout.has(feature);
  const missing = required.filter(feature => !has(feature));
  if (missing.length > 0) {
    throw new Error(`This GPU's WebGPU lacks ${missing.join(', ')}, which the game needs.`);
  }

  // The lighting pass reads every image of the frame at once, which WebGPU's default of 16 sampled textures a shader
  // can't hold. Desktop GPUs give 48 or more. See WebLimits.RaisedSampledImages.
  const sampledTextures = adapter.limits.maxSampledTexturesPerShaderStage;
  if (sampledTextures < 32) {
    throw new Error(`This GPU's WebGPU reads only ${sampledTextures} textures a shader, and the game needs 32.`);
  }

  const features = [...required, ...optional.filter(has)];

  // Every limit as high as the adapter goes, for the renderer's many textures and its large uniform blocks.
  const requiredLimits = {};
  for (const name in adapter.limits) {
    requiredLimits[name] = adapter.limits[name];
  }

  const device = await adapter.requestDevice({ requiredFeatures: features, requiredLimits });
  device.lost.then(info => {
    if (info.reason !== 'destroyed') {
      fail(new Error(`The GPU device was lost: ${info.message}`));
    }
  });
  return { device, info: adapter.info };
}

// How many files the runtime will fetch before it starts, from the boot config it reads too. The runtime counts a file
// only once it starts fetching it, a few at a time, so its own total grows as the bar fills and the bar would jump
// back. Zero when the config can't be read, and then the bar goes by the runtime's total.
async function filesToFetch() {
  try {
    const { config } = await import('./_framework/dotnet.boot.js');
    const kinds = ['wasmNative', 'coreAssembly', 'assembly', 'vfs'];
    return kinds.reduce((sum, kind) => sum + (config.resources?.[kind]?.length ?? 0), 0);
  } catch {
    return 0;
  }
}

// The bar only moves forward, so a total that grows past the one expected holds it still rather than pulling it back.
let shown = 0;

function showProgress(fraction) {
  shown = Math.max(shown, Math.min(1, fraction));
  fill.style.width = `${100 * shown}%`;
}

// Waits until the browser has painted the page as it is now, so what it says shows before a long stretch of work. A tab
// in the background paints nothing and gets no frames, so it waits there a moment at most.
function painted() {
  return new Promise(resolve => {
    requestAnimationFrame(() => setTimeout(resolve, 0));
    setTimeout(resolve, 100);
  });
}

try {
  const [{ device, info }, expected] = await Promise.all([requestDevice(), filesToFetch()]);
  gpu.init(device, info, canvas);

  // A shot mixes by hand and drops the sound, so it needs no speakers. They load while the runtime does.
  if (shot === null) {
    audio.init();
  }

  const runtime = await dotnet
    .withModuleConfig({
      // The engine writes notices to stderr, such as a light kept out of the bake while it moves. They are warnings
      // in the console, not errors: a failure throws and reaches fail(), which logs it as an error.
      printErr: text => console.warn(text),
      onDownloadResourceProgress: (loaded, total) => {
        showProgress(loaded / Math.max(total, expected, 1));
      },
    })
    .withApplicationArguments(...gameArguments())
    .create();

  runtime.setModuleImports('gpu', gpu.imports);
  runtime.setModuleImports('audio', audio.imports);
  runtime.setModuleImports('super', {
    // Game.Run calls this once the game is built; the exports are ready by then.
    start: () => {
      runtime.getAssemblyExports('Super').then(start).catch(fail);
    },
    ...storage,
    ...contentFetch,
    cursor,
  });

  // The game's Main builds the game in one go, which holds the page until it's done, so the full bar and the word
  // show first.
  showProgress(1);
  message.textContent = 'Starting';
  await painted();
  await runtime.runMain();
} catch (error) {
  fail(error);
}
