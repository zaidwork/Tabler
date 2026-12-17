let hasUserGesture = false;

// Auto-unlock Web Audio context on the first user interaction
if (typeof window !== 'undefined') {
  const unlockAudio = () => {
    hasUserGesture = true;
    sounds.init();
    ['click', 'touchstart', 'pointerdown', 'keydown'].forEach(evt => {
      window.removeEventListener(evt, unlockAudio);
    });
  };
  ['click', 'touchstart', 'pointerdown', 'keydown'].forEach(evt => {
    window.addEventListener(evt, unlockAudio, { once: true, passive: true });
  });
}

// Web Audio Synthesizer for instant sound feedback (iOS Safari resume-safe)
class SoundEffects {
  constructor() {
    this.ctx = null;
    this.isUnlocked = false;
  }

  init() {
    if (!hasUserGesture && typeof window !== 'undefined' && navigator.userActivation && !navigator.userActivation.hasBeenActive) {
      return null;
    }
    try {
      if (!this.ctx && typeof window !== 'undefined') {
        const AudioCtx = window.AudioContext || window.webkitAudioContext;
        if (AudioCtx) {
          this.ctx = new AudioCtx();
        }
      }
      return this.ctx;
    } catch {
      return null;
    }
  }

  withContext(callback) {
    try {
      const ctx = this.init();
      if (!ctx) return;
      if (ctx.state === 'suspended') {
        ctx.resume().then(() => {
          this.isUnlocked = ctx.state === 'running';
          try { callback(ctx); } catch {}
        }).catch(() => {});
      } else if (ctx.state === 'running') {
        this.isUnlocked = true;
        callback(ctx);
      }
    } catch {}
  }

  playTap() {
    this.withContext((ctx) => {
      const now = ctx.currentTime;
      const osc = ctx.createOscillator();
      const gain = ctx.createGain();
      osc.type = 'sine';
      osc.frequency.setValueAtTime(450, now);
      osc.frequency.exponentialRampToValueAtTime(150, now + 0.04);
      gain.gain.setValueAtTime(0.12, now);
      gain.gain.exponentialRampToValueAtTime(0.01, now + 0.04);
      osc.connect(gain);
      gain.connect(ctx.destination);
      osc.start(now);
      osc.stop(now + 0.04);
    });
  }

  playAdd() {
    this.withContext((ctx) => {
      const now = ctx.currentTime;
      const osc = ctx.createOscillator();
      const gain = ctx.createGain();
      osc.type = 'triangle';
      osc.frequency.setValueAtTime(520, now);
      osc.frequency.exponentialRampToValueAtTime(780, now + 0.08);
      gain.gain.setValueAtTime(0.15, now);
      gain.gain.exponentialRampToValueAtTime(0.01, now + 0.08);
      osc.connect(gain);
      gain.connect(ctx.destination);
      osc.start(now);
      osc.stop(now + 0.08);
    });
  }

  playSuccess() {
    this.withContext((ctx) => {
      const now = ctx.currentTime;
      const notes = [
        { freq: 523.25, start: 0, dur: 0.15, vol: 0.2 },
        { freq: 659.25, start: 0.1, dur: 0.15, vol: 0.2 },
        { freq: 783.99, start: 0.2, dur: 0.25, vol: 0.25 }
      ];
      notes.forEach(({ freq, start, dur, vol }) => {
        const osc = ctx.createOscillator();
        const gain = ctx.createGain();
        osc.frequency.setValueAtTime(freq, now + start);
        gain.gain.setValueAtTime(vol, now + start);
        gain.gain.exponentialRampToValueAtTime(0.01, now + start + dur);
        osc.connect(gain);
        gain.connect(ctx.destination);
        osc.start(now + start);
        osc.stop(now + start + dur);
      });
    });
  }

  playDelete() {
    this.withContext((ctx) => {
      const now = ctx.currentTime;
      const osc = ctx.createOscillator();
      const gain = ctx.createGain();
      osc.type = 'sawtooth';
      osc.frequency.setValueAtTime(300, now);
      osc.frequency.exponentialRampToValueAtTime(100, now + 0.1);
      gain.gain.setValueAtTime(0.12, now);
      gain.gain.exponentialRampToValueAtTime(0.01, now + 0.1);
      osc.connect(gain);
      gain.connect(ctx.destination);
      osc.start(now);
      osc.stop(now + 0.1);
    });
  }
}

export const sounds = new SoundEffects();
