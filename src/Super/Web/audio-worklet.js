// The speakers' end of the game's sound, on the browser's audio thread: plays the blocks the game sends, in order, and
// silence when it has none. It counts what it played so the page can see it (window.superAudio). See audio.js.
class SuperSpeakers extends AudioWorkletProcessor {
  constructor() {
    super();
    this.blocks = [];
    this.offset = 0;
    this.playing = false;
    this.played = 0;
    this.underruns = 0;
    this.peak = 0;
    this.unreported = 0;
    this.port.onmessage = event => this.blocks.push(event.data);
  }

  process(inputs, outputs) {
    const [left, right] = outputs[0];
    let frame = 0;
    while (frame < left.length && this.blocks.length > 0) {
      const block = this.blocks[0];
      while (frame < left.length && this.offset < block.length) {
        const l = block[this.offset];
        const r = block[this.offset + 1];
        left[frame] = l;
        right[frame] = r;
        this.peak = Math.max(this.peak, Math.abs(l), Math.abs(r));
        this.offset += 2;
        frame++;
      }

      if (this.offset >= block.length) {
        this.blocks.shift();
        this.offset = 0;
      }
    }

    this.played += frame;

    // The game fell behind: what's left of this quantum is silent. Counted once each time the sound breaks up.
    if (frame < left.length) {
      left.fill(0, frame);
      right.fill(0, frame);
      if (this.playing) {
        this.underruns++;
        this.playing = false;
      }
    } else {
      this.playing = true;
    }

    // Four times a second is plenty for a stats line, and keeps the messages off the audio thread's back.
    this.unreported += left.length;
    if (this.unreported >= sampleRate / 4) {
      this.unreported = 0;
      this.port.postMessage({ played: this.played, underruns: this.underruns, peak: this.peak });
    }

    return true;
  }
}

registerProcessor('super-speakers', SuperSpeakers);
