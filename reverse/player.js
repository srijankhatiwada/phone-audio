// Runs on the iPhone's audio thread. Keeps a little sound in hand to ride out Wi-Fi hiccups,
// and speeds up or slows down by at most half a percent so the delay stays steady.
// Reading between two samples needs a proper filter, or high notes turn dull: 16 points, 512 steps in between.
const TAPS = 16, STEPS = 512, FILTER = new Float32Array((STEPS + 1) * TAPS);
for (let s = 0; s <= STEPS; s++) {
  let sum = 0;
  for (let t = 0; t < TAPS; t++) {
    const x = t - 7 - s / STEPS, a = Math.PI * x, edge = x / 8;
    const v = (x === 0 ? 1 : Math.sin(a) / a) * (Math.abs(edge) >= 1 ? 0 : 0.42 + 0.5 * Math.cos(Math.PI * edge) + 0.08 * Math.cos(2 * Math.PI * edge));
    FILTER[s * TAPS + t] = v; sum += v;
  }
  for (let t = 0; t < TAPS; t++) FILTER[s * TAPS + t] /= sum;
}

class Player extends AudioWorkletProcessor {
  constructor(options) {
    super();
    const o = options.processorOptions;
    this.ratio = o.rate / sampleRate;
    this.rate = o.rate;
    this.size = o.rate * 3;
    this.left = new Float32Array(this.size);
    this.right = new Float32Array(this.size);
    this.write = 0; this.read = 0;          // frames since the start
    this.target = o.hold * o.rate;
    this.playing = false; this.gaps = 0; this.skips = 0; this.ticks = 0; this.smooth = 0;
    this.port.onmessage = e => {
      if (e.data.hold) { this.target = e.data.hold * this.rate; this.playing = false; return; }
      const pcm = new Int16Array(e.data);
      for (let i = 0; i < pcm.length; i += 2) {
        const at = this.write++ % this.size;
        this.left[at] = pcm[i] / 32768; this.right[at] = pcm[i + 1] / 32768;
      }
      if (this.write - this.read > this.size - 2000) this.read = this.write - this.target;
    };
  }
  process(inputs, outputs) {
    const out = outputs[0], l = out[0], r = out[1] || out[0], n = l.length;
    let held = this.write - this.read;
    if (++this.ticks % 100 === 0) this.port.postMessage({ held: held / this.rate, gaps: this.gaps, skips: this.skips, playing: this.playing });
    if (!this.playing) {
      if (held < this.target) return true;
      this.read = this.write - this.target; held = this.target; this.smooth = held; this.playing = true;
    }
    if (held < n * this.ratio * 1.01 + 10) { this.playing = false; this.gaps++; return true; }
    if (held > this.target + 0.3 * this.rate) { this.read = this.write - this.target; this.smooth = this.target; this.skips++; }
    this.smooth += (held - this.smooth) * 0.002;
    const step = this.ratio * (1 + Math.max(-0.005, Math.min(0.005, (this.smooth - this.target) / this.rate * 0.04)));
    let p = this.read;
    for (let i = 0; i < n; i++, p += step) {
      const w = Math.floor(p), at = (p - w) * STEPS, k = Math.floor(at), mix = at - k, f = k * TAPS;
      let a = 0, b = 0;
      for (let t = 0; t < TAPS; t++) {
        const c = FILTER[f + t] + (FILTER[f + TAPS + t] - FILTER[f + t]) * mix, from = (w - 7 + t + this.size) % this.size;
        a += this.left[from] * c; b += this.right[from] * c;
      }
      l[i] = a; r[i] = b;
    }
    this.read = p;
    return true;
  }
}
registerProcessor('player', Player);
