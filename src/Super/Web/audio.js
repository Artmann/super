// The game's sound in the page. The game mixes as part of each frame and sends the finished 48 kHz stereo blocks
// here; an AudioWorklet (audio-worklet.js) plays them. Browsers hold sound back until the player clicks or presses a
// key, so until then ahead() says the speakers aren't playing and the game mixes and drops, as with no sound card.
// See "Sound" in docs/web.md.

const sampleRate = 48000;

// For measuring from the console or a test: frames played and sent, how often the sound broke up, and the loudest sample.
const stats = { state: 'off', played: 0, sent: 0, underruns: 0, peak: 0 };
window.superAudio = stats;

let context = null;
let speakers = null;

// When the last frame sent will have played, in the context's seconds.
let playedBy = 0;

// Starts the context and loads the worklet. A page without them stays silent and says why once.
export async function init() {
  if (!window.AudioContext || !window.AudioWorkletNode) {
    stats.state = 'unsupported';
    console.warn('This browser has no AudioWorklet, so the game plays silently.');
    return;
  }

  try {
    context = new AudioContext({ sampleRate, latencyHint: 'interactive' });
    await context.audioWorklet.addModule(new URL('./audio-worklet.js', import.meta.url));
    const node = new AudioWorkletNode(context, 'super-speakers', { numberOfInputs: 0, outputChannelCount: [2] });
    node.port.onmessage = event => Object.assign(stats, event.data);
    node.connect(context.destination);
    speakers = node;
  } catch (error) {
    stats.state = 'failed';
    console.warn(`No sound (${error.message}); the game plays silently.`);
    return;
  }

  const showState = () => {
    stats.state = context.state;
  };
  context.addEventListener('statechange', showState);
  showState();

  // The first click, tap or key lets the sound play. Capturing sees it before the game's own handlers.
  const unlock = () => {
    context.resume().then(() => {
      if (context.state === 'running') {
        window.removeEventListener('pointerdown', unlock, true);
        window.removeEventListener('keydown', unlock, true);
      }
    }).catch(() => {});
  };
  window.addEventListener('pointerdown', unlock, true);
  window.addEventListener('keydown', unlock, true);
}

// Frames sent that haven't played yet, or -1 while the speakers can't play.
function ahead() {
  if (speakers === null || context.state !== 'running') {
    return -1;
  }

  // Once the worklet ran dry, what's sent next plays at once.
  const now = context.currentTime;
  playedBy = Math.max(playedBy, now);
  return Math.round((playedBy - now) * sampleRate);
}

// Takes the blocks the game mixed this frame: interleaved stereo floats, as bytes in the game's memory, which is only
// valid during the call, so they're copied out.
function send(bytes) {
  if (speakers === null) {
    return;
  }

  const samples = new Float32Array(bytes.slice().buffer);
  const frames = samples.length / 2;
  playedBy = Math.max(playedBy, context.currentTime) + frames / sampleRate;
  stats.sent += frames;
  speakers.port.postMessage(samples, [samples.buffer]);
}

export const imports = { ahead, send };
